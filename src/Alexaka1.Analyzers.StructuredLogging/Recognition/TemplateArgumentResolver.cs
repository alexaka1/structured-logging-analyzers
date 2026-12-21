using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace Alexaka1.Analyzers.StructuredLogging.Recognition;

internal readonly struct BoundTemplateArgument
{
    public BoundTemplateArgument(
        IParameterSymbol parameter,
        ArgumentSyntax argument,
        ExpressionSyntax expression,
        int ordinal,
        bool expandedParamsElement = false)
    {
        Parameter = parameter;
        Argument = argument;
        Expression = expression;
        Ordinal = ordinal;
        ExpandedParamsElement = expandedParamsElement;
    }

    public IParameterSymbol Parameter { get; }

    public ArgumentSyntax Argument { get; }

    public ExpressionSyntax Expression { get; }

    public int Ordinal { get; }

    /// <summary>
    /// True when this argument was unpacked from a compiler-synthesized params array
    /// (MEL-style <c>LogInformation("{0}", orderId)</c>), not passed as the params array itself.
    /// </summary>
    public bool ExpandedParamsElement { get; }
}

internal static class TemplateArgumentResolver
{
    public static BoundTemplateArgument? FindTemplate(
        SemanticModel model,
        InvocationExpressionSyntax invocation,
        IMethodSymbol method,
        string templateParameterName,
        CancellationToken cancellationToken)
    {
        return FindTemplate(
            model,
            invocation,
            method,
            templateParameterName,
            cancellationToken,
            out _);
    }

    public static BoundTemplateArgument? FindTemplate(
        SemanticModel model,
        InvocationExpressionSyntax invocation,
        IMethodSymbol method,
        string templateParameterName,
        CancellationToken cancellationToken,
        out List<BoundTemplateArgument> arguments)
    {
        var parameter = FindParameter(method, templateParameterName);
        if (parameter is null)
        {
            arguments = new List<BoundTemplateArgument>(0);
            return null;
        }

        arguments = MapArguments(model, invocation, method, cancellationToken);
        foreach (var mapped in arguments)
        {
            if (SymbolEqualityComparer.Default.Equals(mapped.Parameter, parameter) ||
                mapped.Parameter.Name == templateParameterName)
            {
                return mapped;
            }
        }

        return null;
    }

    public static List<BoundTemplateArgument> MapArguments(
        SemanticModel model,
        InvocationExpressionSyntax invocation,
        IMethodSymbol method,
        CancellationToken cancellationToken)
    {
        var arguments = invocation.ArgumentList.Arguments;
        var results = new List<BoundTemplateArgument>(arguments.Count);
        var parameters = method.Parameters;
        if (parameters.Length == 0 || arguments.Count == 0)
        {
            return results;
        }

        var canUsePositionalFastPath = true;
        for (var i = 0; i < arguments.Count; i++)
        {
            var nameColon = arguments[i].NameColon;
            if (nameColon is null)
            {
                continue;
            }

            if (i >= parameters.Length ||
                parameters[i].IsParams ||
                parameters[i].Name != nameColon.Name.Identifier.ValueText)
            {
                canUsePositionalFastPath = false;
                break;
            }
        }

        if (canUsePositionalFastPath)
        {
            var lastParam = parameters[parameters.Length - 1];
            if (!lastParam.IsParams)
            {
                var count = Math.Min(arguments.Count, parameters.Length);
                for (var i = 0; i < count; i++)
                {
                    results.Add(new BoundTemplateArgument(
                        parameters[i],
                        arguments[i],
                        arguments[i].Expression,
                        parameters[i].Ordinal));
                }

                return results;
            }

            if (arguments.Count != parameters.Length)
            {
                var fixedCount = Math.Min(arguments.Count, parameters.Length - 1);
                for (var i = 0; i < fixedCount; i++)
                {
                    results.Add(new BoundTemplateArgument(
                        parameters[i],
                        arguments[i],
                        arguments[i].Expression,
                        parameters[i].Ordinal));
                }

                for (var i = parameters.Length - 1; i < arguments.Count; i++)
                {
                    results.Add(new BoundTemplateArgument(
                        lastParam,
                        arguments[i],
                        arguments[i].Expression,
                        lastParam.Ordinal,
                        expandedParamsElement: true));
                }

                return results;
            }

            // Exactly one positional argument at the params position:
            // non-null primitives/strings/anonymous objects cannot convert implicitly to an array params parameter.
            var lastArgument = arguments[parameters.Length - 1];
            if (lastParam.Type.TypeKind == TypeKind.Array &&
                (SyntaxFilters.IsNonNullSimpleLiteral(lastArgument.Expression) ||
                 lastArgument.Expression is AnonymousObjectCreationExpressionSyntax))
            {
                for (var i = 0; i < parameters.Length - 1; i++)
                {
                    results.Add(new BoundTemplateArgument(
                        parameters[i],
                        arguments[i],
                        arguments[i].Expression,
                        parameters[i].Ordinal));
                }

                results.Add(new BoundTemplateArgument(
                    lastParam,
                    lastArgument,
                    lastArgument.Expression,
                    lastParam.Ordinal,
                    expandedParamsElement: true));
                return results;
            }
        }

        var operation = model.GetOperation(invocation, cancellationToken);
        if (operation is IInvocationOperation invocationOp)
        {
            foreach (var argumentOp in invocationOp.Arguments)
            {
                if (argumentOp.Parameter is null ||
                    argumentOp.ArgumentKind == ArgumentKind.DefaultValue)
                {
                    continue;
                }

                // Roslyn 4.12+ uses ArgumentKind.ParamCollection (4) alongside ParamArray (3);
                // comparing against Explicit keeps the Roslyn 4.8 compile-time API floor.
                if (argumentOp.ArgumentKind != ArgumentKind.Explicit && argumentOp.Parameter.IsParams)
                {
                    AddImplicitParamsElements(results, argumentOp, invocation.ArgumentList);
                    continue;
                }

                // Roslyn can mark explicitly supplied wrapped arguments (such as `ex!` or `("{A}.")`)
                // as implicit with inner-expression syntax; recover the owning ArgumentSyntax only
                // when it belongs directly to this invocation's argument list (skipping implicit receivers).
                var argumentSyntax = argumentOp.Syntax as ArgumentSyntax
                                     ?? argumentOp.Syntax.FirstAncestorOrSelf<ArgumentSyntax>()
                                     ?? UnwrapExpression(argumentOp.Value)?.FirstAncestorOrSelf<ArgumentSyntax>();
                if (argumentSyntax is null || !ReferenceEquals(argumentSyntax.Parent, invocation.ArgumentList))
                {
                    continue;
                }

                results.Add(new BoundTemplateArgument(
                    argumentOp.Parameter,
                    argumentSyntax,
                    argumentSyntax.Expression,
                    argumentOp.Parameter.Ordinal));
            }

            return results;
        }

        // Fallback when IOperation is unavailable: match by name then by position.
        var used = new HashSet<int>();
        for (var i = 0; i < arguments.Count; i++)
        {
            var argument = arguments[i];
            IParameterSymbol? parameter = null;
            var expandedParamsElement = false;
            if (argument.NameColon != null)
            {
                var name = argument.NameColon.Name.Identifier.ValueText;
                foreach (var candidate in method.Parameters)
                {
                    if (candidate.Name == name)
                    {
                        parameter = candidate;
                        break;
                    }
                }
            }
            else
            {
                for (var p = 0; p < method.Parameters.Length; p++)
                {
                    if (used.Contains(p))
                    {
                        continue;
                    }

                    parameter = method.Parameters[p];
                    break;
                }

                if (parameter != null &&
                    parameter.IsParams &&
                    results.Count >= parameter.Ordinal &&
                    !IsExplicitParamsArrayArgument(model, argument.Expression, parameter, cancellationToken))
                {
                    // A positional argument after the fixed parameters belongs
                    // to the same params parameter. Keep it available for the
                    // following arguments and retain each argument as an
                    // expanded element.
                    expandedParamsElement = true;
                }
            }

            if (parameter is null)
            {
                continue;
            }

            if (!expandedParamsElement)
            {
                used.Add(parameter.Ordinal);
            }

            results.Add(new BoundTemplateArgument(
                parameter,
                argument,
                argument.Expression,
                parameter.Ordinal,
                expandedParamsElement));
        }

        return results;
    }

    private static bool IsExplicitParamsArrayArgument(
        SemanticModel model,
        ExpressionSyntax expression,
        IParameterSymbol parameter,
        CancellationToken cancellationToken)
    {
        var sourceType = model.GetTypeInfo(expression, cancellationToken).Type;
        return sourceType is not null &&
               model.Compilation is CSharpCompilation compilation &&
               compilation.ClassifyConversion(sourceType, parameter.Type).IsImplicit;
    }

    private static void AddImplicitParamsElements(
        List<BoundTemplateArgument> results,
        IArgumentOperation argumentOp,
        ArgumentListSyntax argumentList)
    {
        if (argumentOp.Parameter is not { IsParams: true })
        {
            return;
        }

        var value = argumentOp.Value;
        while (value is IConversionOperation conversion)
        {
            value = conversion.Operand;
        }

        // For array params, elements live in the initializer; for C# 13 params collections
        // (such as NLog 6 `params ReadOnlySpan<object?>`), they are direct ChildOperations.
        // Using ChildOperations keeps the Roslyn 4.8 compile-time API floor.
        IOperation elementContainer;
        if (value is IArrayCreationOperation arrayCreation)
        {
            if (arrayCreation.Initializer is null)
            {
                return;
            }

            elementContainer = arrayCreation.Initializer;
        }
        else
        {
            elementContainer = value;
        }

        var expanded = new List<BoundTemplateArgument>();
        foreach (var element in elementContainer.ChildOperations)
        {
            if (!TryBindExpandedElement(element, argumentOp.Parameter, argumentList, out var bound))
            {
                // Skipping a hole would shift later indexes onto the wrong arguments.
                return;
            }

            expanded.Add(bound);
        }

        results.AddRange(expanded);
    }

    private static bool TryBindExpandedElement(
        IOperation element,
        IParameterSymbol parameter,
        ArgumentListSyntax argumentList,
        out BoundTemplateArgument bound)
    {
        var expression = UnwrapExpression(element);
        var argumentSyntax = expression?.FirstAncestorOrSelf<ArgumentSyntax>();
        if (argumentSyntax is null || !ReferenceEquals(argumentSyntax.Parent, argumentList))
        {
            bound = default;
            return false;
        }

        bound = new BoundTemplateArgument(
            parameter,
            argumentSyntax,
            argumentSyntax.Expression,
            parameter.Ordinal,
            expandedParamsElement: true);
        return true;
    }

    private static ExpressionSyntax? UnwrapExpression(IOperation element)
    {
        var current = element;
        while (current is IConversionOperation conversion)
        {
            current = conversion.Operand;
        }

        return current.Syntax as ExpressionSyntax ?? (current.Syntax as ArgumentSyntax)?.Expression;
    }

    private static IParameterSymbol? FindParameter(IMethodSymbol method, string name)
    {
        foreach (var parameter in method.Parameters)
        {
            if (parameter.Name == name)
            {
                return parameter;
            }
        }

        return null;
    }
}
