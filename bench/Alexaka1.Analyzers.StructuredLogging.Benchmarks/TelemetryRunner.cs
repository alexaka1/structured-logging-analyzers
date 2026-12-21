using System.Collections.Immutable;
using System.Globalization;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Diagnostics.Telemetry;

namespace Alexaka1.Analyzers.StructuredLogging.Benchmarks;

internal static class TelemetryRunner
{
    public static void Verify()
    {
        var current = AnalyzerLoader.LoadCurrent("VerifyCurrent");
        var baseline = AnalyzerLoader.TryLoadBaseline("VerifyBaseline");
        var noop4 = NoOp4Analyzer.Instance;
        var references = Workloads.CreateReferences();

        Console.WriteLine($"Current assembly:  {current.GetType().Assembly.Location}");
        Console.WriteLine($"Baseline assembly: {baseline?.GetType().Assembly.Location ?? "(none — pass --baseline <dll> to compare)"}");
        Console.WriteLine($"Roslyn version:    {typeof(CSharpCompilation).Assembly.GetName().Version}");
        Console.WriteLine($"Runtime version:   {Environment.Version}");

        if (baseline is not null && baseline.GetType().Assembly == current.GetType().Assembly)
        {
            throw new InvalidOperationException("Baseline and current loaded the exact same assembly instance.");
        }

        foreach (var workload in Workloads.AllNames)
        {
            var trees = Workloads.CreateTrees(workload);
            AssertCompilesCleanly(workload, Workloads.CreateCompilation(trees, references));

            var currentOutcome = RunWithTelemetry(Workloads.CreateCompilation(trees, references), current);
            AssertTelemetryShape(workload, "Current", currentOutcome.Telemetry);

            var currentDirect = RunDirectAsync(Workloads.CreateCompilation(trees, references), current)
                .GetAwaiter().GetResult();
            var currentKeys = DiagnosticKeys(currentOutcome.Diagnostics);
            var directKeys = DiagnosticKeys(currentDirect);
            if (!currentKeys.SequenceEqual(directKeys))
            {
                throw new InvalidOperationException(
                    $"GetAnalyzerDiagnosticsAsync mismatch on {workload}: telemetry={currentKeys.Length}, direct={directKeys.Length}.");
            }

            var noopOutcome = RunWithTelemetry(Workloads.CreateCompilation(trees, references), noop4);
            AssertTelemetryShape(workload, "NoOp4", noopOutcome.Telemetry);

            if (workload is "Logging_500_Diagnostics" or "MultiFileAlias_16")
            {
                if (currentKeys.Length == 0)
                {
                    throw new InvalidOperationException($"Expected non-zero diagnostics on {workload}.");
                }
            }
            else if (currentKeys.Length != 0)
            {
                throw new InvalidOperationException(
                    $"Expected 0 diagnostics on {workload}, got {currentKeys.Length}.");
            }

            if (baseline is not null)
            {
                var baselineOutcome = RunWithTelemetry(Workloads.CreateCompilation(trees, references), baseline);
                AssertTelemetryShape(workload, "Baseline", baselineOutcome.Telemetry);

                var baselineKeys = DiagnosticKeys(baselineOutcome.Diagnostics);
                if (!baselineKeys.SequenceEqual(currentKeys))
                {
                    throw new InvalidOperationException(
                        $"Diagnostic mismatch between baseline ({baselineKeys.Length}) and current ({currentKeys.Length}) on {workload}.");
                }
            }

            Console.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"  [OK] {workload,-24} diags={currentKeys.Length,4} | actions={currentOutcome.Telemetry.SyntaxNodeActionsCount} | concurrent={currentOutcome.Telemetry.Concurrent}"));
        }
    }

    public static void RunTelemetry(int warmup, int iterations)
    {
        if (warmup < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(warmup), warmup, "Warmup count must be non-negative.");
        }

        if (iterations < 2)
        {
            throw new ArgumentOutOfRangeException(nameof(iterations), iterations, "Iterations must be at least 2.");
        }

        var current = AnalyzerLoader.LoadCurrent("TelemetryCurrent");
        var baseline = AnalyzerLoader.TryLoadBaseline("TelemetryBaseline");
        var noop4 = NoOp4Analyzer.Instance;
        var references = Workloads.CreateReferences();

        Console.WriteLine($"Current assembly:  {current.GetType().Assembly.Location}");
        Console.WriteLine($"Baseline assembly: {baseline?.GetType().Assembly.Location ?? "(none)"}");
        Console.WriteLine($"Roslyn version:    {typeof(CSharpCompilation).Assembly.GetName().Version}");
        Console.WriteLine($"Runtime version:   {Environment.Version}");
        Console.WriteLine();

        foreach (var preBoundMode in new[] { false, true })
        {
            var modeLabel = preBoundMode ? "PreBoundCompilation" : "FreshCompilation";
            Console.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"=== {modeLabel} — AnalyzerTelemetryInfo.ExecutionTime (warmup={warmup}, n={iterations}, interleaved) ==="));

            if (baseline is not null)
            {
                Console.WriteLine(
                    $"| {"Workload",-24} | {"NoOp4 Med (ms)",14} | {"Base Med (ms)",13} | {"Base Mean±CI95",17} | {"Curr Med (ms)",13} | {"Curr Mean±CI95",17} | {"Med Speedup",11} | {"Mean Speedup",12} |");
                Console.WriteLine(
                    $"|{new string('-', 26)}|{new string('-', 15)}:|{new string('-', 14)}:|{new string('-', 18)}:|{new string('-', 14)}:|{new string('-', 18)}:|{new string('-', 12)}:|{new string('-', 13)}:|");
            }
            else
            {
                Console.WriteLine(
                    $"| {"Workload",-24} | {"NoOp4 Med (ms)",14} | {"Curr Med (ms)",13} | {"Curr Mean±CI95",17} | {"Curr StdDev",11} |");
                Console.WriteLine(
                    $"|{new string('-', 26)}|{new string('-', 15)}:|{new string('-', 14)}:|{new string('-', 18)}:|{new string('-', 12)}:|");
            }

            double sumBaseMed = 0;
            double sumBaseMean = 0;
            double sumCurrMed = 0;
            double sumCurrMean = 0;

            foreach (var workload in Workloads.AllNames)
            {
                var trees = Workloads.CreateTrees(workload);
                CSharpCompilation? preBound = null;
                if (preBoundMode)
                {
                    preBound = Workloads.CreateCompilation(trees, references);
                    _ = preBound.GetDiagnostics();
                }

                CSharpCompilation NextCompilation() => preBound ?? Workloads.CreateCompilation(trees, references);

                for (var w = 0; w < warmup; w++)
                {
                    _ = RunWithTelemetry(NextCompilation(), noop4);
                    if (baseline is not null)
                    {
                        _ = RunWithTelemetry(NextCompilation(), baseline);
                    }

                    _ = RunWithTelemetry(NextCompilation(), current);
                }

                var noopTimes = new double[iterations];
                var baseTimes = baseline is not null ? new double[iterations] : null;
                var currTimes = new double[iterations];

                for (var i = 0; i < iterations; i++)
                {
                    if (baseline is not null && baseTimes is not null)
                    {
                        switch (i % 3)
                        {
                            case 0:
                                noopTimes[i] = MeasureExecMs(NextCompilation(), noop4);
                                baseTimes[i] = MeasureExecMs(NextCompilation(), baseline);
                                currTimes[i] = MeasureExecMs(NextCompilation(), current);
                                break;
                            case 1:
                                baseTimes[i] = MeasureExecMs(NextCompilation(), baseline);
                                currTimes[i] = MeasureExecMs(NextCompilation(), current);
                                noopTimes[i] = MeasureExecMs(NextCompilation(), noop4);
                                break;
                            default:
                                currTimes[i] = MeasureExecMs(NextCompilation(), current);
                                noopTimes[i] = MeasureExecMs(NextCompilation(), noop4);
                                baseTimes[i] = MeasureExecMs(NextCompilation(), baseline);
                                break;
                        }
                    }
                    else if (i % 2 == 0)
                    {
                        noopTimes[i] = MeasureExecMs(NextCompilation(), noop4);
                        currTimes[i] = MeasureExecMs(NextCompilation(), current);
                    }
                    else
                    {
                        currTimes[i] = MeasureExecMs(NextCompilation(), current);
                        noopTimes[i] = MeasureExecMs(NextCompilation(), noop4);
                    }
                }

                var noopStats = SampleStats.Compute(noopTimes);
                var currStats = SampleStats.Compute(currTimes);
                sumCurrMed += currStats.Median;
                sumCurrMean += currStats.Mean;

                if (baseTimes is not null)
                {
                    var baseStats = SampleStats.Compute(baseTimes);
                    sumBaseMed += baseStats.Median;
                    sumBaseMean += baseStats.Mean;
                    var medSpeedup = currStats.Median > 0 ? baseStats.Median / currStats.Median : double.PositiveInfinity;
                    var meanSpeedup = currStats.Mean > 0 ? baseStats.Mean / currStats.Mean : double.PositiveInfinity;

                    Console.WriteLine(string.Create(
                        CultureInfo.InvariantCulture,
                        $"| {workload,-24} | {noopStats.Median,14:F3} | {baseStats.Median,13:F3} | {baseStats.Mean,7:F3} ± {baseStats.Ci95,7:F3} | {currStats.Median,13:F3} | {currStats.Mean,7:F3} ± {currStats.Ci95,7:F3} | {medSpeedup,10:F2}x | {meanSpeedup,11:F2}x |"));
                }
                else
                {
                    Console.WriteLine(string.Create(
                        CultureInfo.InvariantCulture,
                        $"| {workload,-24} | {noopStats.Median,14:F3} | {currStats.Median,13:F3} | {currStats.Mean,7:F3} ± {currStats.Ci95,7:F3} | {currStats.StdDev,11:F3} |"));
                }
            }

            if (baseline is not null)
            {
                Console.WriteLine(string.Create(
                    CultureInfo.InvariantCulture,
                    $"| {"TOTAL (sum)",-24} | {"—",14} | {sumBaseMed,13:F3} | {sumBaseMean,17:F3} | {sumCurrMed,13:F3} | {sumCurrMean,17:F3} | {sumBaseMed / sumCurrMed,10:F2}x | {sumBaseMean / sumCurrMean,11:F2}x |"));
            }
            else
            {
                Console.WriteLine(string.Create(
                    CultureInfo.InvariantCulture,
                    $"| {"TOTAL (sum)",-24} | {"—",14} | {sumCurrMed,13:F3} | {sumCurrMean,17:F3} | {"—",11} |"));
            }

            Console.WriteLine();
        }
    }

    private static double MeasureExecMs(CSharpCompilation compilation, DiagnosticAnalyzer analyzer) =>
        RunWithTelemetry(compilation, analyzer).Telemetry.ExecutionTime.TotalMilliseconds;

    private static (ImmutableArray<Diagnostic> Diagnostics, AnalyzerTelemetryInfo Telemetry) RunWithTelemetry(
        CSharpCompilation compilation,
        DiagnosticAnalyzer analyzer)
    {
        var options = new CompilationWithAnalyzersOptions(
            new AnalyzerOptions(ImmutableArray<AdditionalText>.Empty),
            onAnalyzerException: static (exception, _, _) => throw exception,
            concurrentAnalysis: false,
            logAnalyzerExecutionTime: true);
        var compilationWithAnalyzers = compilation.WithAnalyzers(ImmutableArray.Create(analyzer), options);
        var result = compilationWithAnalyzers
            .GetAnalysisResultAsync(CancellationToken.None)
            .GetAwaiter()
            .GetResult();
        return (result.GetAllDiagnostics(analyzer), result.AnalyzerTelemetryInfo[analyzer]);
    }

    private static Task<ImmutableArray<Diagnostic>> RunDirectAsync(
        CSharpCompilation compilation,
        DiagnosticAnalyzer analyzer)
    {
        var options = new CompilationWithAnalyzersOptions(
            new AnalyzerOptions(ImmutableArray<AdditionalText>.Empty),
            onAnalyzerException: static (exception, _, _) => throw exception,
            concurrentAnalysis: false,
            logAnalyzerExecutionTime: false);
        var compilationWithAnalyzers = compilation.WithAnalyzers(ImmutableArray.Create(analyzer), options);
        return compilationWithAnalyzers.GetAnalyzerDiagnosticsAsync(CancellationToken.None);
    }

    private static void AssertCompilesCleanly(string workload, CSharpCompilation compilation)
    {
        var errors = compilation.GetDiagnostics()
            .Where(static diagnostic =>
                diagnostic.Severity == DiagnosticSeverity.Error &&
                diagnostic.Id is not ("CS8795" or "CS0759"))
            .Select(static diagnostic => $"{diagnostic.Id}: {diagnostic.GetMessage(CultureInfo.InvariantCulture)}")
            .ToArray();

        if (errors.Length > 0)
        {
            throw new InvalidOperationException(
                $"Benchmark workload '{workload}' failed to compile cleanly: {string.Join("; ", errors)}");
        }
    }

    private static void AssertTelemetryShape(string workload, string label, AnalyzerTelemetryInfo telemetry)
    {
        if (!telemetry.Concurrent ||
            telemetry.CompilationStartActionsCount != 1 ||
            telemetry.SyntaxNodeActionsCount != 4 ||
            telemetry.SyntaxTreeActionsCount != 0 ||
            telemetry.SemanticModelActionsCount != 0 ||
            telemetry.OperationActionsCount != 0 ||
            telemetry.SymbolActionsCount != 0)
        {
            throw new InvalidOperationException(
                $"Unexpected telemetry shape for {label} on {workload}: " +
                $"Concurrent={telemetry.Concurrent}, CompStart={telemetry.CompilationStartActionsCount}, " +
                $"SyntaxNode={telemetry.SyntaxNodeActionsCount}, SyntaxTree={telemetry.SyntaxTreeActionsCount}, " +
                $"SemanticModel={telemetry.SemanticModelActionsCount}, Operation={telemetry.OperationActionsCount}, " +
                $"Symbol={telemetry.SymbolActionsCount}.");
        }
    }

    private static string[] DiagnosticKeys(ImmutableArray<Diagnostic> diagnostics)
    {
        return diagnostics
            .Where(static d => d.Id.StartsWith("AASL", StringComparison.Ordinal))
            .Select(static d =>
                $"{d.Id}:{d.Location.GetLineSpan().Path}:{d.Location.SourceSpan.Start}:{d.Location.SourceSpan.Length}:{d.GetMessage(CultureInfo.InvariantCulture)}")
            .OrderBy(static key => key, StringComparer.Ordinal)
            .ToArray();
    }

    private readonly record struct SampleStats(double Mean, double Median, double StdDev, double Ci95)
    {
        public static SampleStats Compute(double[] values)
        {
            var sorted = (double[])values.Clone();
            Array.Sort(sorted);
            var n = sorted.Length;
            var median = n % 2 == 1
                ? sorted[n / 2]
                : 0.5 * (sorted[(n / 2) - 1] + sorted[n / 2]);
            var mean = sorted.Average();
            var variance = sorted.Sum(v => (v - mean) * (v - mean)) / (n - 1);
            var stdDev = Math.Sqrt(variance);
            var ci95 = StudentTCritical95(n - 1) * stdDev / Math.Sqrt(n);
            return new SampleStats(mean, median, stdDev, ci95);
        }

        private static double StudentTCritical95(int df)
        {
            return df switch
            {
                <= 1 => 12.706,
                2 => 4.303,
                3 => 3.182,
                4 => 2.776,
                5 => 2.571,
                6 => 2.447,
                7 => 2.365,
                8 => 2.306,
                9 => 2.262,
                <= 14 => 2.160,
                <= 19 => 2.093,
                <= 24 => 2.064,
                <= 29 => 2.045,
                <= 39 => 2.021,
                <= 59 => 2.000,
                _ => 1.960
            };
        }
    }
}
