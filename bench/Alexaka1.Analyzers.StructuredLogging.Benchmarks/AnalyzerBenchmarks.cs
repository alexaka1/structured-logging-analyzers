using System.Collections.Immutable;

using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Order;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Alexaka1.Analyzers.StructuredLogging.Benchmarks;

public abstract class AnalyzerBenchmarkBase
{
    private ImmutableArray<DiagnosticAnalyzer> _baselineAnalyzers;
    private ImmutableArray<DiagnosticAnalyzer> _currentAnalyzers;
    private ImmutableArray<DiagnosticAnalyzer> _noop4Analyzers;
    private CompilationWithAnalyzersOptions _options = null!;

    public static IEnumerable<string> WorkloadNames => Workloads.AllNames;

    [ParamsSource(nameof(WorkloadNames))]
    public string Workload { get; set; } = null!;

    protected ImmutableArray<MetadataReference> References { get; private set; }

    protected ImmutableArray<SyntaxTree> Trees { get; private set; }

    [GlobalSetup]
    public virtual void GlobalSetup()
    {
        References = Workloads.CreateReferences();
        Trees = Workloads.CreateTrees(Workload);

        var baseline = AnalyzerLoader.TryLoadBaseline($"Baseline_{GetType().Name}");
        _baselineAnalyzers = baseline is not null
            ? ImmutableArray.Create(baseline)
            : ImmutableArray<DiagnosticAnalyzer>.Empty;
        _currentAnalyzers = ImmutableArray.Create(AnalyzerLoader.LoadCurrent($"Current_{GetType().Name}"));
        _noop4Analyzers = ImmutableArray.Create<DiagnosticAnalyzer>(NoOp4Analyzer.Instance);

        _options = new CompilationWithAnalyzersOptions(
            new AnalyzerOptions(ImmutableArray<AdditionalText>.Empty),
            onAnalyzerException: static (exception, _, _) => throw exception,
            concurrentAnalysis: false,
            logAnalyzerExecutionTime: false);
    }

    protected abstract CSharpCompilation GetCompilation();

    protected Task<int> RunBaselineAsync()
    {
        if (_baselineAnalyzers.IsEmpty)
        {
            throw new InvalidOperationException(
                $"Baseline benchmark requires --baseline <path> or {AnalyzerLoader.BaselineEnvVar}.");
        }

        return RunAsync(_baselineAnalyzers);
    }

    protected Task<int> RunCurrentAsync() => RunAsync(_currentAnalyzers);

    protected Task<int> RunNoOp4Async() => RunAsync(_noop4Analyzers);

    private async Task<int> RunAsync(ImmutableArray<DiagnosticAnalyzer> analyzers)
    {
        var compilation = GetCompilation();
        var compilationWithAnalyzers = compilation.WithAnalyzers(analyzers, _options);
        var diagnostics = await compilationWithAnalyzers
            .GetAnalyzerDiagnosticsAsync(CancellationToken.None)
            .ConfigureAwait(false);
        return diagnostics.Length;
    }
}

/// <summary>
/// Measures analyzer execution on a fresh <see cref="CSharpCompilation"/> per invocation
/// (reusing pre-parsed immutable syntax trees and metadata references). Calls
/// <see cref="CompilationWithAnalyzers.GetAnalyzerDiagnosticsAsync"/> so Roslyn only binds
/// what the analyzer itself queries.
/// </summary>
[MemoryDiagnoser]
[MedianColumn]
[Orderer(SummaryOrderPolicy.Declared)]
public class FreshCompilationBenchmarks : AnalyzerBenchmarkBase
{
    protected override CSharpCompilation GetCompilation() => Workloads.CreateCompilation(Trees, References);

    [Benchmark(Baseline = true)]
    public Task<int> Baseline() => RunBaselineAsync();

    [Benchmark]
    public Task<int> Current() => RunCurrentAsync();

    [Benchmark]
    public Task<int> NoOp4Floor() => RunNoOp4Async();
}

/// <summary>
/// Measures analyzer execution on an already-compiled <see cref="CSharpCompilation"/> whose
/// declarations and symbols have been built once during setup (modeling <c>dotnet build</c>
/// or an active IDE compilation where the compiler already owns symbol resolution).
/// Each invocation still runs a fresh <see cref="CompilationWithAnalyzers"/> driver and
/// per-tree <see cref="SemanticModel"/>.
/// </summary>
[MemoryDiagnoser]
[MedianColumn]
[Orderer(SummaryOrderPolicy.Declared)]
public class PreBoundCompilationBenchmarks : AnalyzerBenchmarkBase
{
    private CSharpCompilation _compilation = null!;

    public override void GlobalSetup()
    {
        base.GlobalSetup();
        _compilation = Workloads.CreateCompilation(Trees, References);
        _ = _compilation.GetDiagnostics();
    }

    protected override CSharpCompilation GetCompilation() => _compilation;

    [Benchmark(Baseline = true)]
    public Task<int> Baseline() => RunBaselineAsync();

    [Benchmark]
    public Task<int> Current() => RunCurrentAsync();

    [Benchmark]
    public Task<int> NoOp4Floor() => RunNoOp4Async();
}
