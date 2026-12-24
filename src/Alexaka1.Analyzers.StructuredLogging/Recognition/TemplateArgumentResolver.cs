using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace Alexaka1.Analyzers.StructuredLogging.Recognition;

internal sealed class BoundTemplateArgument(
    IParameterSymbol parameter,
    ArgumentSyntax argument,
    bool expandedParamsElement = false)
{
    public IParameterSymbol Parameter { get; } = parameter;

    public ArgumentSyntax Argument { get; } = argument;

    public ExpressionSyntax Expression { get; } = argument.Expression;

    public int Ordinal { get; } = parameter.Ordinal;

    /// <summary>
    /// True when this argument was unpacked from a compiler-synthesized params array
    /// (MEL-style <c>LogInformation("{0}", orderId)</c>), not passed as the params array itself.
    /// </summary>
    public bool ExpandedParamsElement { get; } = expandedParamsElement;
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

    /// <param name="isResolved">
    /// True when overload resolution chose <paramref name="method" />. Its bound conversions then replace the
    /// much slower <c>GetOperation</c>.
    /// </param>
    public static BoundTemplateArgument? FindTemplate(
        SemanticModel model,
        InvocationExpressionSyntax invocation,
        IMethodSymbol method,
        string templateParameterName,
        CancellationToken cancellationToken,
        out List<BoundTemplateArgument> arguments,
        bool isResolved = false)
    {
        if (FindParameter(method, templateParameterName) is null)
        {
            arguments = new List<BoundTemplateArgument>(0);
            return null;
        }

        arguments = MapArguments(model, invocation, method, cancellationToken, isResolved);
        foreach (var mapped in arguments)
        {
            if (mapped.Parameter.Name == templateParameterName)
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
        CancellationToken cancellationToken,
        bool isResolved = false)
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
                AddPositional(results, arguments, parameters, Math.Min(arguments.Count, parameters.Length));
                return results;
            }

            var isExpanded = arguments.Count != parameters.Length
                ? true
                : IsExpandedParamsElement(
                    model,
                    arguments[parameters.Length - 1].Expression,
                    lastParam,
                    isResolved,
                    cancellationToken);
            if (isExpanded is { } expanded)
            {
                AddPositional(results, arguments, parameters, Math.Min(arguments.Count, parameters.Length - 1));
                for (var i = parameters.Length - 1; i < arguments.Count; i++)
                {
                    results.Add(new BoundTemplateArgument(lastParam, arguments[i], expanded));
                }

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

                if (argumentOp.ArgumentKind is ArgumentKind.ParamArray or ArgumentKind.ParamCollection)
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

                results.Add(new BoundTemplateArgument(argumentOp.Parameter, argumentSyntax));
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

            results.Add(new BoundTemplateArgument(parameter, argument, expandedParamsElement));
        }

        return results;
    }

    private static void AddPositional(
        List<BoundTemplateArgument> results,
        SeparatedSyntaxList<ArgumentSyntax> arguments,
        ImmutableArray<IParameterSymbol> parameters,
        int count)
    {
        for (var i = 0; i < count; i++)
        {
            results.Add(new BoundTemplateArgument(parameters[i], arguments[i]));
        }
    }

    /// <summary>
    /// Decides whether the only argument at the params position is an element or the array itself. Null when
    /// only <see cref="IInvocationOperation" /> can tell, which costs an operation tree for the whole method body.
    /// </summary>
    private static bool? IsExpandedParamsElement(
        SemanticModel model,
        ExpressionSyntax expression,
        IParameterSymbol parameter,
        bool isResolved,
        CancellationToken cancellationToken)
    {
        if (parameter.Type is not IArrayTypeSymbol array)
        {
            return null;
        }

        // Non-null primitives, strings and anonymous objects cannot convert implicitly to an array.
        if (SyntaxFilters.IsNonNullSimpleLiteral(expression) ||
            expression is AnonymousObjectCreationExpressionSyntax)
        {
            return true;
        }

        if (!isResolved)
        {
            return null;
        }

        var converted = model.GetTypeInfo(expression, cancellationToken).ConvertedType;
        if (SymbolEqualityComparer.Default.Equals(converted, array.ElementType))
        {
            return true;
        }

        return SymbolEqualityComparer.Default.Equals(converted, array) ? false : null;
    }

    private static bool IsExplicitParamsArrayArgument(
        SemanticModel model,
        ExpressionSyntax expression,
        IParameterSymbol parameter,
        CancellationToken cancellationToken)
    {
        var sourceType = model.GetTypeInfo(expression, cancellationToken).Type;
        return sourceType is not null &&
               model.Compilation.ClassifyConversion(sourceType, parameter.Type).IsImplicit;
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

        var elements = value switch
        {
            IArrayCreationOperation { Initializer: { } initializer } => initializer.ElementValues,
            // C# 13 params collections, such as NLog 6 `params ReadOnlySpan<object?>`.
            ICollectionExpressionOperation collection => collection.Elements,
            _ => ImmutableArray<IOperation>.Empty
        };

        var expanded = new List<BoundTemplateArgument>();
        foreach (var element in elements)
        {
            if (BindExpandedElement(element, argumentOp.Parameter, argumentList) is not { } bound)
            {
                // Skipping a hole would shift later indexes onto the wrong arguments.
                return;
            }

            expanded.Add(bound);
        }

        results.AddRange(expanded);
    }

    private static BoundTemplateArgument? BindExpandedElement(
        IOperation element,
        IParameterSymbol parameter,
        ArgumentListSyntax argumentList)
    {
        var argumentSyntax = UnwrapExpression(element)?.FirstAncestorOrSelf<ArgumentSyntax>();
        return argumentSyntax is null || !ReferenceEquals(argumentSyntax.Parent, argumentList)
            ? null
            : new BoundTemplateArgument(parameter, argumentSyntax, expandedParamsElement: true);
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
