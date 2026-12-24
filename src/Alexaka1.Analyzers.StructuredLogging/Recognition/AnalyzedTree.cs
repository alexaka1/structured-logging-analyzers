using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

using Alexaka1.Analyzers.StructuredLogging.Configuration;

namespace Alexaka1.Analyzers.StructuredLogging.Recognition;

/// <summary>What the analyzer remembers about one syntax tree for the lifetime of a compilation.</summary>
internal sealed class AnalyzedTree(SyntaxTree tree, AnalyzerOptions options)
{
    private AnalyzerSettings? _settings;

    public bool IsGenerated { get; } = GeneratedCode.IsGenerated(tree, options);

    public AnalyzerSettings Settings =>
        _settings ??= AnalyzerSettings.From(options.AnalyzerConfigOptionsProvider, tree);
}
