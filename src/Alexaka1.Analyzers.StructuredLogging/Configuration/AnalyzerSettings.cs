using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

using Alexaka1.Analyzers.StructuredLogging.Classification;

namespace Alexaka1.Analyzers.StructuredLogging.Configuration;

internal sealed class AnalyzerSettings
{
    private const string Prefix = "dotnet_code_quality." + DiagnosticIds.Prefix;
    private const string Template = "dotnet_code_quality." + DiagnosticIds.InconsistentTemplatePropertyNaming;
    private const string Context = "dotnet_code_quality." + DiagnosticIds.InconsistentContextPropertyNaming;
    private const string Naming = ".property_naming";
    private const string Ignored = ".ignored_properties_regex";

    private readonly PropertyNamingStyle? _prefixNaming;
    private readonly PropertyNamingStyle? _templateNaming;
    private readonly PropertyNamingStyle? _contextNaming;
    private readonly string? _prefixIgnored;
    private readonly string? _templateIgnored;
    private readonly string? _contextIgnored;

    private AnalyzerSettings(
        PropertyNamingStyle? prefixNaming,
        PropertyNamingStyle? templateNaming,
        PropertyNamingStyle? contextNaming,
        string? prefixIgnored,
        string? templateIgnored,
        string? contextIgnored)
    {
        _prefixNaming = prefixNaming;
        _templateNaming = templateNaming;
        _contextNaming = contextNaming;
        _prefixIgnored = prefixIgnored;
        _templateIgnored = templateIgnored;
        _contextIgnored = contextIgnored;
    }

    public static AnalyzerSettings From(AnalyzerConfigOptionsProvider provider, SyntaxTree tree)
    {
        var options = provider.GetOptions(tree);
        return new AnalyzerSettings(
            ParseNaming(Read(options, Prefix + Naming)),
            ParseNaming(Read(options, Template + Naming)),
            ParseNaming(Read(options, Context + Naming)),
            Read(options, Prefix + Ignored),
            Read(options, Template + Ignored),
            Read(options, Context + Ignored));
    }

    public PropertyNamingStyle GetNaming(string diagnosticId)
    {
        if (diagnosticId == DiagnosticIds.InconsistentContextPropertyNaming)
        {
            return _contextNaming ?? _prefixNaming ?? PropertyNamingStyle.PascalCase;
        }

        return _templateNaming ?? _prefixNaming ?? PropertyNamingStyle.PascalCase;
    }

    public bool TemplateNamingIsSemanticConventions =>
        GetNaming(DiagnosticIds.InconsistentTemplatePropertyNaming) == PropertyNamingStyle.SemanticConventions;

    public bool IsIgnored(string propertyName, RegexCache cache, string diagnosticId)
    {
        var rulePattern = diagnosticId == DiagnosticIds.InconsistentContextPropertyNaming
            ? _contextIgnored
            : _templateIgnored;

        if (!string.IsNullOrEmpty(rulePattern) &&
            cache.TryMatch(rulePattern!, propertyName, out var ruleMatch))
        {
            return ruleMatch;
        }

        return !string.IsNullOrEmpty(_prefixIgnored) &&
               cache.TryMatch(_prefixIgnored!, propertyName, out var prefixMatch) &&
               prefixMatch;
    }

    private static string? Read(AnalyzerConfigOptions options, string key) =>
        options.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value) ? value : null;

    private static PropertyNamingStyle? ParseNaming(string? value)
    {
        switch (value?.Trim().ToLowerInvariant())
        {
            case "pascal_case":
            case "pascalcase":
                return PropertyNamingStyle.PascalCase;
            case "camel_case":
            case "camelcase":
                return PropertyNamingStyle.CamelCase;
            case "snake_case":
            case "snakecase":
                return PropertyNamingStyle.SnakeCase;
            case "elastic_naming":
            case "elastic":
                return PropertyNamingStyle.ElasticNaming;
            case "semantic_conventions":
            case "semantic_convention":
            case "semconv":
                return PropertyNamingStyle.SemanticConventions;
            default:
                return null;
        }
    }
}
