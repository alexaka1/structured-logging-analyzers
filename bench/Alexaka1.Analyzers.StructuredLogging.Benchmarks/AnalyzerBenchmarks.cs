using System.Collections.Immutable;

using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Order;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Alexaka1.Analyzers.StructuredLogging.Benchmarks;

/// <summary>
/// Each benchmark case runs in its own BenchmarkDotNet process, and the per-target setups load
/// only the analyzer that case measures.
/// </summary>
[MemoryDiagnoser]
[MedianColumn]
[Orderer(SummaryOrderPolicy.Declared)]
public abstract class AnalyzerBenchmarks
{
    private ImmutableArray<DiagnosticAnalyzer> _analyzers;

    public static IEnumerable<string> WorkloadNames => Workloads.Names;

    [ParamsSource(nameof(WorkloadNames))] public string Workload { get; set; } = null!;

    internal Workload Input { get; private set; } = null!;

    [GlobalSetup(Target = nameof(Baseline))]
    public void SetupBaseline() => Setup(AnalyzerLoader.LoadBaseline());

    [GlobalSetup(Target = nameof(Current))]
    public void SetupCurrent() => Setup(AnalyzerLoader.LoadCurrent());

    [GlobalSetup(Target = nameof(NoOp4Floor))]
    public void SetupNoOp4Floor() => Setup(new NoOp4Analyzer());

    [Benchmark(Baseline = true)]
    public Task<int> Baseline() => RunAsync(_analyzers);

    [Benchmark]
    public Task<int> Current() => RunAsync(_analyzers);

    [Benchmark]
    public Task<int> NoOp4Floor() => RunAsync(_analyzers);

    protected virtual void Setup(DiagnosticAnalyzer analyzer)
    {
        Input = Workloads.Create(Workload);
        _analyzers = [analyzer];
    }

    protected abstract Task<int> RunAsync(ImmutableArray<DiagnosticAnalyzer> analyzers);
}

/// <summary>
/// <c>dotnet build</c> cost: a new compilation per operation with compiler diagnostics and the
/// analyzer driven together, so the result is dominated by compiler binding. Read
/// <c>Current - NoOp4Floor</c> as the analyzer's share of build time and allocations.
/// </summary>
public class BuildBenchmarks : AnalyzerBenchmarks
{
    protected override async Task<int> RunAsync(ImmutableArray<DiagnosticAnalyzer> analyzers) =>
        (await AnalyzerRunner.BuildAsync(Input, analyzers).ConfigureAwait(false)).Length;
}

/// <summary>
/// IDE cost per edit: semantic analysis of one document through a new
/// <see cref="CompilationWithAnalyzers"/> over the same project compilation. Includes the
/// analyzer's compilation-start work, which the IDE repeats for every new compilation snapshot.
/// </summary>
public class IdeDocumentBenchmarks : AnalyzerBenchmarks
{
    private Compilation _projectCompilation = null!;

    protected override void Setup(DiagnosticAnalyzer analyzer)
    {
        base.Setup(analyzer);
        _projectCompilation = Input.CreateCompilation();
    }

    protected override async Task<int> RunAsync(ImmutableArray<DiagnosticAnalyzer> analyzers) =>
        (await AnalyzerRunner.AnalyzeDocumentAsync(_projectCompilation, Input, analyzers).ConfigureAwait(false)).Length;
}
