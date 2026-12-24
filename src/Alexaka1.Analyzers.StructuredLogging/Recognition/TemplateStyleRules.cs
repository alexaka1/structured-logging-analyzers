using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

using Alexaka1.Analyzers.StructuredLogging.Classification;
using Alexaka1.Analyzers.StructuredLogging.Configuration;
using Alexaka1.Analyzers.StructuredLogging.Mapping;
using Alexaka1.Analyzers.StructuredLogging.Parsing;

namespace Alexaka1.Analyzers.StructuredLogging.Recognition;

internal static class TemplateStyleRules
{
    public static void AnalyzeNamed(
        SyntaxNodeAnalysisContext context,
        ref TemplateTarget target,
        PropertyHole[] named,
        AnalyzerSettings settings,
        RegexCache regexCache,
        IReadOnlyList<ExpressionSyntax?>? argumentExpressions = null,
        bool uniquifyDuplicates = false)
    {
        AnalyzeDuplicates(
            context,
            ref target,
            named,
            settings,
            argumentExpressions,
            uniquifyDuplicates);
        AnalyzeNaming(context, ref target, named, settings, regexCache);
    }

    public static void AnalyzePositional(
        SyntaxNodeAnalysisContext context,
        ref TemplateTarget target,
        PropertyHole[] positional,
        IReadOnlyList<IParameterSymbol>? templateParameters,
        IReadOnlyList<ExpressionSyntax?>? argumentExpressions,
        AnalyzerSettings settings,
        bool renameAllTogether = false)
    {
        if (!target.TryGetMap(context.CancellationToken, out var map))
        {
            return;
        }

        var allowRewrite = target.ResolveAllowRewrite(context.CancellationToken) &&
                           map.AllowRewrite &&
                           HasSequentialPositionalIndices(positional);
        var style = settings.GetNaming(DiagnosticIds.InconsistentTemplatePropertyNaming);
        string?[]? leafNames = null;
        string?[]? qualifiedNames = null;
        if (allowRewrite && templateParameters is not null && templateParameters.Count == positional.Length)
        {
            leafNames = SuggestFromParameters(templateParameters, style);
        }
        else if (allowRewrite && argumentExpressions is not null)
        {
            SuggestFromArguments(argumentExpressions, style, out leafNames, out qualifiedNames);
        }

        if (renameAllTogether && positional.Length > 1)
        {
            // One action on the first hole renames the whole template.
            var renameAll = leafNames is not null && Array.TrueForAll(leafNames, name => !string.IsNullOrEmpty(name))
                ? ImmutableDictionary<string, string?>.Empty
                    .Add(FixProperties.TemplateNames, string.Join("|", leafNames))
                : null;
            for (var i = 0; i < positional.Length; i++)
            {
                ReportHole(context, map, positional[i], Descriptors.PositionalPropertyUsed,
                    i == 0 ? renameAll : null);
            }

            return;
        }

        for (var i = 0; i < positional.Length; i++)
        {
            var hole = positional[i];
            ImmutableDictionary<string, string?>? properties = null;
            var leaf = leafNames?[i];
            if (!string.IsNullOrEmpty(leaf))
            {
                var qualified = qualifiedNames?[i];
                properties = RenameProperties(
                    hole,
                    leaf!,
                    allowRewrite: true,
                    string.IsNullOrEmpty(qualified) || qualified == leaf ? null : qualified);
            }

            ReportHole(context, map, hole, Descriptors.PositionalPropertyUsed, properties);
        }
    }

    private static bool HasSequentialPositionalIndices(PropertyHole[] positional)
    {
        for (var i = 0; i < positional.Length; i++)
        {
            if (!positional[i].TryGetPositionalIndex(out var index) || index != i)
            {
                return false;
            }
        }

        return true;
    }

    private static string?[] SuggestFromParameters(
        IReadOnlyList<IParameterSymbol> templateParameters,
        PropertyNamingStyle style)
    {
        var names = new string?[templateParameters.Count];
        var used = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < templateParameters.Count; i++)
        {
            var suggested = PropertyNaming.Suggest(templateParameters[i].Name, style);
            // The generator ignores case, so `{UserId}` cannot choose between `userId` and `userID`.
            if (LoggerMessageParameterMapper.NamesMatch(suggested, templateParameters[i].Name) &&
                ((IMethodSymbol)templateParameters[i].ContainingSymbol).Parameters.Count(p =>
                    LoggerMessageParameterMapper.NamesMatch(suggested, p.Name)) == 1 &&
                used.Add(suggested))
            {
                names[i] = suggested;
            }
        }

        return names;
    }

    private static void SuggestFromArguments(
        IReadOnlyList<ExpressionSyntax?> argumentExpressions,
        PropertyNamingStyle style,
        out string?[] leafNames,
        out string?[] qualifiedNames)
    {
        leafNames = new string?[argumentExpressions.Count];
        qualifiedNames = new string?[argumentExpressions.Count];
        var usedLeaf = new HashSet<string>(StringComparer.Ordinal);
        var usedQualified = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < argumentExpressions.Count; i++)
        {
            var expression = argumentExpressions[i];
            if (expression is null)
            {
                continue;
            }

            var leaf = ExpressionPropertyName.TrySuggest(expression, style, ExpressionPropertyName.Kind.Leaf);
            if (!string.IsNullOrEmpty(leaf))
            {
                leafNames[i] = ExpressionPropertyName.Uniquify(leaf!, usedLeaf);
            }

            var qualified = ExpressionPropertyName.TrySuggest(expression, style, ExpressionPropertyName.Kind.Qualified);
            if (!string.IsNullOrEmpty(qualified))
            {
                qualifiedNames[i] = ExpressionPropertyName.Uniquify(qualified!, usedQualified);
            }
        }
    }

    public static void AnalyzeTrailingPeriod(
        SyntaxNodeAnalysisContext context,
        ref TemplateTarget target)
    {
        var value = target.Value;
        if (value.Length == 0 || value[value.Length - 1] != '.' ||
            (value.Length > 1 && value[value.Length - 2] == '.'))
        {
            return;
        }

        if (!target.TryGetMap(context.CancellationToken, out var map))
        {
            return;
        }

        var last = LastFragment(context.SemanticModel, map.Expression, context.CancellationToken);
        if (!ReferenceEquals(map.Expression, last) &&
            LiteralSpanMapper.TryMap(context.SemanticModel, last, context.CancellationToken, out var fragmentMap))
        {
            map = fragmentMap;
        }

        var text = map.Value;
        if (text.Length == 0 || text[text.Length - 1] != '.')
        {
            return;
        }

        var span = map.TryGetSpan(text.Length - 1, 1) ?? last.Span;
        var properties = target.ResolveAllowRewrite(context.CancellationToken) && map.AllowRewrite
            ? ImmutableDictionary<string, string?>.Empty
            : ImmutableDictionary<string, string?>.Empty.Add(FixProperties.AllowRewrite, "false");
        context.ReportDiagnostic(Diagnostic.Create(
            Descriptors.LogMessageIsSentence,
            Location.Create(last.SyntaxTree, span),
            properties));
    }

    public static bool HasDuplicateNames(PropertyHole[] named)
    {
        for (var i = 0; i < named.Length; i++)
        {
            for (var j = i + 1; j < named.Length; j++)
            {
                if (named[i].PropertyName == named[j].PropertyName)
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static void AnalyzeDuplicates(
        SyntaxNodeAnalysisContext context,
        ref TemplateTarget target,
        PropertyHole[] named,
        AnalyzerSettings settings,
        IReadOnlyList<ExpressionSyntax?>? argumentExpressions,
        bool uniquifyDuplicates)
    {
        if (!HasDuplicateNames(named))
        {
            return;
        }

        bool[]? duplicate = null;
        for (var i = 0; i < named.Length; i++)
        {
            var name = named[i].PropertyName;
            for (var j = i + 1; j < named.Length; j++)
            {
                if (name != named[j].PropertyName)
                {
                    continue;
                }

                if (target.IsSpecialPlaceholder(name))
                {
                    break;
                }

                duplicate ??= new bool[named.Length];
                duplicate[i] = true;
                duplicate[j] = true;
            }
        }

        if (duplicate is null)
        {
            return;
        }

        if (!target.TryGetMap(context.CancellationToken, out var map))
        {
            return;
        }

        var allowRewrite = target.ResolveAllowRewrite(context.CancellationToken) && map.AllowRewrite;
        var style = settings.GetNaming(DiagnosticIds.InconsistentTemplatePropertyNaming);
        string?[]? leafNames = null;
        string?[]? qualifiedNames = null;
        if (allowRewrite && uniquifyDuplicates)
        {
            SuggestDuplicateNames(
                named,
                duplicate,
                argumentExpressions,
                style,
                out leafNames,
                out qualifiedNames);
        }

        for (var i = 0; i < named.Length; i++)
        {
            if (!duplicate[i])
            {
                continue;
            }

            ImmutableDictionary<string, string?>? properties = null;
            var allowHoleRewrite = allowRewrite && named[i].BindsArgument &&
                                   !ContainsWhitespace(named[i].PropertyName);
            if (allowHoleRewrite && uniquifyDuplicates)
            {
                properties = DuplicateFixProperties(named[i], leafNames?[i], qualifiedNames?[i]);
            }
            else if (!allowHoleRewrite)
            {
                properties = ImmutableDictionary<string, string?>.Empty.Add(FixProperties.AllowRewrite, "false");
            }

            ReportHole(context, map, named[i], Descriptors.DuplicateTemplateProperty, properties);
        }
    }

    private static ImmutableDictionary<string, string?>? DuplicateFixProperties(
        PropertyHole hole,
        string? leaf,
        string? qualified)
    {
        if (leaf is null || leaf == hole.PropertyName)
        {
            return null;
        }

        return RenameProperties(hole, leaf, allowRewrite: true, qualified);
    }

    private static ImmutableDictionary<string, string?> RenameProperties(
        PropertyHole hole,
        string suggested,
        bool allowRewrite,
        string? qualified = null)
    {
        var properties = ImmutableDictionary.CreateBuilder<string, string?>();
        properties.Add(FixProperties.SuggestedName, suggested);
        properties.Add(FixProperties.PropertyName, hole.PropertyName);
        properties.Add(FixProperties.NameLogicalStart, hole.NameStartIndex.ToString(CultureInfo.InvariantCulture));
        properties.Add(FixProperties.NameLogicalLength, hole.NameLength.ToString(CultureInfo.InvariantCulture));
        properties.Add(FixProperties.AllowRewrite, allowRewrite ? "true" : "false");
        if (qualified is not null)
        {
            properties.Add(FixProperties.QualifiedSuggestedName, qualified);
        }

        return properties.ToImmutable();
    }

    private static void SuggestDuplicateNames(
        PropertyHole[] named,
        bool[] duplicate,
        IReadOnlyList<ExpressionSyntax?>? argumentExpressions,
        PropertyNamingStyle style,
        out string?[] leafNames,
        out string?[] qualifiedNames)
    {
        leafNames = new string?[named.Length];
        qualifiedNames = new string?[named.Length];
        var usedPrimary = new HashSet<string>(StringComparer.Ordinal);
        var usedQualified = new HashSet<string>(StringComparer.Ordinal);
        var kept = new HashSet<string>(StringComparer.Ordinal);

        // No new name may equal a current one. One hole of each group can keep its name.
        foreach (var hole in named)
        {
            usedPrimary.Add(hole.PropertyName);
            usedQualified.Add(hole.PropertyName);
        }

        for (var i = 0; i < named.Length; i++)
        {
            if (!duplicate[i])
            {
                continue;
            }

            var expression = argumentExpressions?[i];
            var current = named[i].PropertyName;
            var leaf = SuggestDuplicateName(named[i], expression, style, ExpressionPropertyName.Kind.Leaf);
            var qualified = SuggestDuplicateName(named[i], expression, style, ExpressionPropertyName.Kind.Qualified);
            var primaryRaw = !string.Equals(leaf, current, StringComparison.Ordinal)
                ? leaf
                : qualified;
            var primary = primaryRaw == current && kept.Add(current)
                ? current
                : ExpressionPropertyName.Uniquify(primaryRaw, usedPrimary);
            if (primary is null)
            {
                continue;
            }

            leafNames[i] = primary;
            usedQualified.Add(primary);

            if (!string.Equals(qualified, current, StringComparison.Ordinal) &&
                !string.Equals(qualified, primaryRaw, StringComparison.Ordinal))
            {
                qualifiedNames[i] = ExpressionPropertyName.Uniquify(qualified, usedQualified);
            }
        }
    }

    private static string SuggestDuplicateName(
        PropertyHole hole,
        ExpressionSyntax? expression,
        PropertyNamingStyle style,
        ExpressionPropertyName.Kind kind)
    {
        if (expression is not null)
        {
            var fromArgument = ExpressionPropertyName.TrySuggest(expression, style, kind);
            if (!string.IsNullOrEmpty(fromArgument))
            {
                return fromArgument!;
            }
        }

        return PropertyNaming.Suggest(hole.PropertyName, style);
    }

    private static void AnalyzeNaming(
        SyntaxNodeAnalysisContext context,
        ref TemplateTarget target,
        PropertyHole[] named,
        AnalyzerSettings settings,
        RegexCache regexCache)
    {
        var style = settings.GetNaming(DiagnosticIds.InconsistentTemplatePropertyNaming);
        TemplateSourceMap? map = null;
        string[]? suggestions = null;
        var allowRewrite = false;
        foreach (var hole in named)
        {
            var suggested = PropertyNaming.Suggest(hole.PropertyName, style);
            if (string.Equals(suggested, hole.PropertyName, StringComparison.Ordinal))
            {
                continue;
            }

            if (target.IsSpecialPlaceholder(hole.PropertyName))
            {
                continue;
            }

            if (settings.IsIgnored(hole.PropertyName, regexCache, DiagnosticIds.InconsistentTemplatePropertyNaming))
            {
                continue;
            }

            if (map is null)
            {
                if (!target.TryGetMap(context.CancellationToken, out map))
                {
                    return;
                }

                allowRewrite = target.ResolveAllowRewrite(context.CancellationToken) && map.AllowRewrite;
            }

            suggestions ??= SuggestAll(named, style);
            var properties = RenameProperties(
                hole,
                suggested,
                allowRewrite &&
                hole.BindsArgument &&
                !ContainsWhitespace(hole.PropertyName) &&
                !MergesWithAnotherHole(named, suggestions, hole.PropertyName, suggested) &&
                target.CanRename(hole.PropertyName, suggested));

            context.ReportDiagnostic(Diagnostic.Create(
                Descriptors.InconsistentTemplatePropertyNaming,
                HoleLocation(map, hole),
                properties,
                hole.PropertyName,
                suggested));
        }
    }

    // Array.ConvertAll would need a closure over the style, which C# allocates even when every name is fine.
    private static string[] SuggestAll(PropertyHole[] named, PropertyNamingStyle style)
    {
        var suggestions = new string[named.Length];
        for (var i = 0; i < named.Length; i++)
        {
            suggestions[i] = PropertyNaming.Suggest(named[i].PropertyName, style);
        }

        return suggestions;
    }

    private static bool MergesWithAnotherHole(
        PropertyHole[] named,
        string[] suggestions,
        string current,
        string suggested)
    {
        for (var i = 0; i < named.Length; i++)
        {
            if ((suggestions[i] == suggested || named[i].PropertyName == suggested) &&
                named[i].PropertyName != current)
            {
                return true;
            }
        }

        return false;
    }

    // Serilog treats names containing whitespace as literal text, so renaming them changes binding.
    private static bool ContainsWhitespace(string name)
    {
        foreach (var character in name)
        {
            if (char.IsWhiteSpace(character))
            {
                return true;
            }
        }

        return false;
    }

    private static void ReportHole(
        SyntaxNodeAnalysisContext context,
        TemplateSourceMap map,
        PropertyHole hole,
        DiagnosticDescriptor descriptor,
        ImmutableDictionary<string, string?>? properties)
    {
        context.ReportDiagnostic(Diagnostic.Create(
            descriptor,
            HoleLocation(map, hole),
            properties));
    }

    internal static Location HoleLocation(TemplateSourceMap map, PropertyHole hole)
    {
        var tree = map.Expression.SyntaxTree;
        var span = map.TryGetSpan(hole.StartIndex, hole.Length);
        if (span is null)
        {
            return Location.Create(tree, map.Expression.Span);
        }

        return Location.Create(tree, span.Value);
    }

    private static ExpressionSyntax LastFragment(
        SemanticModel model,
        ExpressionSyntax expression,
        CancellationToken cancellationToken)
    {
        while (true)
        {
            expression = LiteralSpanMapper.Unwrap(expression);
            if (expression is not BinaryExpressionSyntax binary || !binary.IsKind(SyntaxKind.AddExpression))
            {
                return expression;
            }

            expression = model.GetConstantValue(binary.Right, cancellationToken).Value is ""
                ? binary.Left
                : binary.Right;
        }
    }
}
