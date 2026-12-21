using System.Collections.Immutable;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Diagnostics.Telemetry;

namespace Alexaka1.Analyzers.StructuredLogging.Benchmarks;

/// <summary>
/// The Roslyn entry points every mode measures. Each call builds a new
/// <see cref="CompilationWithAnalyzers"/>, because its <c>AnalysisResultBuilder</c> records
/// completed analyzers per file and later requests for the same scope return the stored
/// diagnostics without running any analyzer callback.
/// </summary>
internal static class AnalyzerRunner
{
    /// <summary>
    /// <c>dotnet build</c>: a new compilation per call, compiler diagnostics plus analyzers on one
    /// event queue, concurrent like <c>csc</c>. <see cref="CompilationWithAnalyzers.GetAllDiagnosticsAsync(CancellationToken)"/>
    /// always runs <c>Compilation.GetDiagnostics</c>, so binding is paid even by an analyzer that
    /// registers no actions, exactly as in a real build.
    /// </summary>
    public static Task<ImmutableArray<Diagnostic>> BuildAsync(
        Workload workload,
        ImmutableArray<DiagnosticAnalyzer> analyzers,
        Action<Exception, DiagnosticAnalyzer, Diagnostic>? onAnalyzerException = null)
    {
        var options = new CompilationWithAnalyzersOptions(
            workload.Options,
            onAnalyzerException: onAnalyzerException,
            concurrentAnalysis: true,
            logAnalyzerExecutionTime: false);
        return workload.CreateCompilation()
            .WithAnalyzers(analyzers, options)
            .GetAllDiagnosticsAsync(CancellationToken.None);
    }

    /// <summary>
    /// IDE semantic analysis of one open document after an edit: a new
    /// <see cref="CompilationWithAnalyzers"/> over the same project compilation, sequential like the
    /// IDE's per-document analyzer executor. Roslyn forks the compilation on every request, so the
    /// document's method bodies are rebound each call; the declaration table and metadata symbols
    /// are shared across forks, as they are between IDE snapshots.
    /// </summary>
    public static Task<ImmutableArray<Diagnostic>> AnalyzeDocumentAsync(
        Compilation projectCompilation,
        Workload workload,
        ImmutableArray<DiagnosticAnalyzer> analyzers,
        Action<Exception, DiagnosticAnalyzer, Diagnostic>? onAnalyzerException = null)
    {
        var options = new CompilationWithAnalyzersOptions(
            workload.Options,
            onAnalyzerException: onAnalyzerException,
            concurrentAnalysis: false,
            logAnalyzerExecutionTime: false);
        var compilationWithAnalyzers = projectCompilation.WithAnalyzers(analyzers, options);
        var model = compilationWithAnalyzers.Compilation.GetSemanticModel(workload.Document);
        return compilationWithAnalyzers.GetAnalyzerSemanticDiagnosticsAsync(model, filterSpan: null,
            CancellationToken.None);
    }

    /// <summary>
    /// Time spent inside the analyzer's own callbacks. Only the state-tracking
    /// <c>GetAnalysisResultAsync</c> overloads record it, and recording adds a stopwatch per
    /// callback, so the timing benchmarks never enable it.
    /// </summary>
    public static async Task<(ImmutableArray<Diagnostic> Diagnostics, AnalyzerTelemetryInfo Telemetry)> MeasureAsync(
        Compilation compilation,
        Workload workload,
        DiagnosticAnalyzer analyzer,
        bool documentOnly,
        Action<Exception, DiagnosticAnalyzer, Diagnostic>? onAnalyzerException = null)
    {
        var options = new CompilationWithAnalyzersOptions(
            workload.Options,
            onAnalyzerException: onAnalyzerException,
            concurrentAnalysis: false,
            logAnalyzerExecutionTime: true);
        var compilationWithAnalyzers = compilation.WithAnalyzers([analyzer], options);
        var result = documentOnly
            ? await compilationWithAnalyzers.GetAnalysisResultAsync(
                compilationWithAnalyzers.Compilation.GetSemanticModel(workload.Document),
                filterSpan: null,
                CancellationToken.None).ConfigureAwait(false)
            : await compilationWithAnalyzers.GetAnalysisResultAsync(CancellationToken.None).ConfigureAwait(false);
        return (result.GetAllDiagnostics(analyzer), result.AnalyzerTelemetryInfo[analyzer]);
    }
}
