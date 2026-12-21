using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Alexaka1.Analyzers.StructuredLogging.Benchmarks;

/// <summary>
/// Resolves per-tree options through Roslyn's own <see cref="AnalyzerConfigSet"/>, the same
/// section matching the compiler applies to <c>.editorconfig</c> files.
/// </summary>
internal sealed class EditorConfigOptionsProvider : AnalyzerConfigOptionsProvider
{
    private static readonly DictionaryOptions Empty = new(ImmutableDictionary<string, string>.Empty);

    private readonly ImmutableDictionary<SyntaxTree, AnalyzerConfigOptions> _treeOptions;

    public EditorConfigOptionsProvider(ImmutableArray<SyntaxTree> trees, string editorConfig, string editorConfigPath)
    {
        var configSet =
            AnalyzerConfigSet.Create(ImmutableArray.Create(AnalyzerConfig.Parse(editorConfig, editorConfigPath)));
        _treeOptions = trees.ToImmutableDictionary(
            static tree => tree,
            tree => (AnalyzerConfigOptions)new DictionaryOptions(
                configSet.GetOptionsForSourcePath(tree.FilePath).AnalyzerOptions));
    }

    public override AnalyzerConfigOptions GlobalOptions => Empty;

    public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) =>
        _treeOptions.TryGetValue(tree, out var options) ? options : Empty;

    public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => Empty;

    private sealed class DictionaryOptions(ImmutableDictionary<string, string> values) : AnalyzerConfigOptions
    {
        private readonly ImmutableDictionary<string, string> _values = values.WithComparers(KeyComparer);

        public override bool TryGetValue(string key, [NotNullWhen(true)] out string? value) =>
            _values.TryGetValue(key, out value);
    }
}
