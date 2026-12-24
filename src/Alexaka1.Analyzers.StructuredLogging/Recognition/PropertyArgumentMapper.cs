using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

using Alexaka1.Analyzers.StructuredLogging.Parsing;

namespace Alexaka1.Analyzers.StructuredLogging.Recognition;

internal static class PropertyArgumentMapper
{
    public static ExpressionSyntax?[] ArgumentsForNamedHoles(
        List<BoundTemplateArgument> arguments,
        BoundTemplateArgument template,
        PropertyHole[] holes)
    {
        if (holes.Length == 1 &&
            holes[0].BindsArgument &&
            arguments.Count == 2 &&
            arguments[1].Ordinal > template.Ordinal &&
            IsTemplateValue(arguments[1].Parameter) &&
            !(arguments[1].Parameter.IsParams && !arguments[1].ExpandedParamsElement))
        {
            return [arguments[1].Expression];
        }

        var later = CollectLaterArguments(arguments, template);
        var result = new ExpressionSyntax?[holes.Length];
        var argumentIndex = 0;
        for (var i = 0; i < holes.Length; i++)
        {
            if (holes[i].BindsArgument)
            {
                result[i] = ArgumentAt(later, argumentIndex++);
            }
        }

        return result;
    }

    /// <summary>True when the values are one opaque params array, whose elements are not visible in source.</summary>
    public static bool IsOpaqueParamsArray(
        List<BoundTemplateArgument> arguments,
        BoundTemplateArgument template) => IsOpaqueParamsArray(CollectLaterArguments(arguments, template));

    private static bool IsOpaqueParamsArray(List<BoundTemplateArgument> later) =>
        later.Count == 1 &&
        later[0].Parameter.IsParams &&
        !later[0].ExpandedParamsElement &&
        GetArrayElements(later[0].Expression).Count == 0;

    public static ExpressionSyntax?[] ArgumentsForPositionalNames(
        List<BoundTemplateArgument> arguments,
        BoundTemplateArgument template,
        int holeCount)
    {
        var later = CollectLaterArguments(arguments, template);
        var result = new ExpressionSyntax?[holeCount];
        if (IsOpaqueParamsArray(later))
        {
            return result;
        }

        for (var i = 0; i < holeCount; i++)
        {
            result[i] = ArgumentAt(later, i);
        }

        return result;
    }

    public static int IndexOfArgument(
        List<BoundTemplateArgument> arguments,
        BoundTemplateArgument template,
        ArgumentSyntax targetArgument)
    {
        var later = CollectLaterArguments(arguments, template);
        for (var i = 0; i < later.Count; i++)
        {
            if (later[i].Argument == targetArgument)
            {
                return i;
            }
        }

        return -1;
    }

    private static List<BoundTemplateArgument> CollectLaterArguments(
        List<BoundTemplateArgument> arguments,
        BoundTemplateArgument template)
    {
        var later = new List<BoundTemplateArgument>(arguments.Count);
        foreach (var argument in arguments)
        {
            if (argument.Ordinal <= template.Ordinal || !IsTemplateValue(argument.Parameter))
            {
                continue;
            }

            // Only named arguments can be out of order.
            var index = later.Count;
            while (index > 0 && IsBefore(argument, later[index - 1]))
            {
                index--;
            }

            later.Insert(index, argument);
        }

        return later;
    }

    private static bool IsBefore(BoundTemplateArgument left, BoundTemplateArgument right) =>
        left.Ordinal != right.Ordinal
            ? left.Ordinal < right.Ordinal
            : left.Argument.SpanStart < right.Argument.SpanStart;

    /// <summary>
    /// False for `eventId` in a wrapper such as `Audit(string template, int eventId, params object[] values)`.
    /// </summary>
    public static bool IsTemplateValue(IParameterSymbol parameter) =>
        parameter.IsParams ||
        parameter.OriginalDefinition.Type is { SpecialType: SpecialType.System_Object } or ITypeParameterSymbol
            or IDynamicTypeSymbol ||
        parameter.ContainingSymbol is not IMethodSymbol { Parameters: var parameters } ||
        (!parameters[parameters.Length - 1].IsParams &&
         // `[CallerMemberName] string caller = ""` and its siblings.
         !parameter.GetAttributes().Any(attribute => attribute.AttributeClass is
         {
             Name: "CallerMemberNameAttribute" or "CallerFilePathAttribute" or "CallerLineNumberAttribute"
             or "CallerArgumentExpressionAttribute"
         }));

    private static ExpressionSyntax? ArgumentAt(List<BoundTemplateArgument> later, int holeIndex)
    {
        if (later.Count == 1 &&
            later[0].Parameter.IsParams &&
            !later[0].ExpandedParamsElement)
        {
            var elements = GetArrayElements(later[0].Expression);
            if (elements.Count > 0)
            {
                return holeIndex < elements.Count ? elements[holeIndex] : null;
            }
        }

        if (holeIndex >= later.Count)
        {
            return null;
        }

        return later[holeIndex].Expression;
    }

    internal static List<ExpressionSyntax> GetArrayElements(ExpressionSyntax expression)
    {
        var elements = new List<ExpressionSyntax>();
        switch (expression)
        {
            // Not casts: a user-defined conversion can produce a different array.
            case ParenthesizedExpressionSyntax parenthesized:
                return GetArrayElements(parenthesized.Expression);
            case PostfixUnaryExpressionSyntax suppression
                when suppression.IsKind(SyntaxKind.SuppressNullableWarningExpression):
                return GetArrayElements(suppression.Operand);
            case ArrayCreationExpressionSyntax array when array.Initializer != null:
                foreach (var item in array.Initializer.Expressions)
                {
                    elements.Add(item);
                }

                break;
            case ImplicitArrayCreationExpressionSyntax implicitArray:
                foreach (var item in implicitArray.Initializer.Expressions)
                {
                    elements.Add(item);
                }

                break;
            case CollectionExpressionSyntax collection:
                foreach (var item in collection.Elements)
                {
                    if (item is not ExpressionElementSyntax expressionElement)
                    {
                        elements.Clear();
                        return elements;
                    }

                    elements.Add(expressionElement.Expression);
                }

                break;
        }

        return elements;
    }
}
