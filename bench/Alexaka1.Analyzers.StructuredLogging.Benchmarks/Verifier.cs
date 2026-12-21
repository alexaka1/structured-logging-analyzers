using System.Collections.Immutable;
using System.Globalization;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Diagnostics.Telemetry;

namespace Alexaka1.Analyzers.StructuredLogging.Benchmarks;

/// <summary>
/// Checks that every workload measures what the benchmarks claim before any timing is trusted.
/// </summary>
internal static class Verifier
{
    public static async Task RunAsync()
    {
        var current = AnalyzerLoader.LoadCurrent();
        var baseline = AnalyzerLoader.BaselinePath is null ? null : AnalyzerLoader.LoadBaseline();

        Console.WriteLine(
            $"Current:  {current.GetType().Assembly.Location} ({AnalyzerLoader.ReadMvid(AnalyzerLoader.CurrentPath)})");
        Console.WriteLine(baseline is null
            ? "Baseline: (none; pass --baseline <dll> to compare)"
            : $"Baseline: {baseline.GetType().Assembly.Location} ({AnalyzerLoader.ReadMvid(AnalyzerLoader.BaselinePath!)})");
        Console.WriteLine($"Roslyn:   {typeof(CSharpCompilation).Assembly.GetName().Version}");
        Console.WriteLine($"Runtime:  {Environment.Version}");

        if (AppDomain.CurrentDomain.GetAssemblies().Any(static a =>
                a.GetName().Name == "Alexaka1.Analyzers.StructuredLogging" &&
                System.Runtime.Loader.AssemblyLoadContext.GetLoadContext(a) ==
                System.Runtime.Loader.AssemblyLoadContext.Default))
        {
            throw new InvalidOperationException("The analyzer was loaded into the default AssemblyLoadContext.");
        }

        foreach (var name in Workloads.Names)
        {
            var workload = Workloads.Create(name);
            AssertCompiles(workload);

            var build = await AnalyzerRunner.BuildAsync(workload, [current]).ConfigureAwait(false);
            AssertNoAnalyzerFailures(name, "Current build", build);

            var buildKeys = Keys(build);
            if (workload.ExpectsDiagnostics != (buildKeys.Length > 0))
            {
                throw new InvalidOperationException(
                    $"{name}: expected diagnostics={workload.ExpectsDiagnostics}, got {buildKeys.Length}.");
            }

            if (buildKeys.Any(static key => key.Contains(".g.cs:", StringComparison.Ordinal)))
            {
                throw new InvalidOperationException($"{name}: reported a diagnostic in a generated tree.");
            }

            var projectCompilation = workload.CreateCompilation();
            var documentDiagnostics = await AnalyzerRunner.AnalyzeDocumentAsync(projectCompilation, workload, [current])
                .ConfigureAwait(false);
            AssertNoAnalyzerFailures(name, "Current document", documentDiagnostics);
            var documentKeys = Keys(documentDiagnostics);
            var expectedDocumentKeys = buildKeys
                .Where(key => key.Contains($":{workload.Document.FilePath}:", StringComparison.Ordinal)).ToArray();
            if (!documentKeys.SequenceEqual(expectedDocumentKeys))
            {
                throw new InvalidOperationException(
                    $"{name}: document analysis reported {documentKeys.Length} diagnostics, the build reported {expectedDocumentKeys.Length} in that document.");
            }

            var (currentTelemetryDiagnostics, currentTelemetry) = await AnalyzerRunner
                .MeasureAsync(workload.CreateCompilation(), workload, current, documentOnly: false)
                .ConfigureAwait(false);
            AssertNoAnalyzerFailures(name, "Current telemetry", currentTelemetryDiagnostics);
            AssertShape(name, "Current", currentTelemetry, workload.ExpectedSyntaxNodeActions);
            var (noOpTelemetryDiagnostics, noOpTelemetry) = await AnalyzerRunner
                .MeasureAsync(workload.CreateCompilation(), workload, new NoOp4Analyzer(), documentOnly: false)
                .ConfigureAwait(false);
            AssertNoAnalyzerFailures(name, "NoOp4 telemetry", noOpTelemetryDiagnostics);
            AssertShape(name, "NoOp4", noOpTelemetry, 4);

            await AssertNoCacheHitsAsync(workload, projectCompilation).ConfigureAwait(false);

            var parity = "";
            if (baseline is not null)
            {
                var (baselineTelemetryDiagnostics, baselineTelemetry) = await AnalyzerRunner
                    .MeasureAsync(workload.CreateCompilation(), workload, baseline, documentOnly: false)
                    .ConfigureAwait(false);
                AssertNoAnalyzerFailures(name, "Baseline telemetry", baselineTelemetryDiagnostics);
                AssertShape(name, "Baseline", baselineTelemetry, workload.ExpectedSyntaxNodeActions);
                var baselineBuild = await AnalyzerRunner.BuildAsync(workload, [baseline]).ConfigureAwait(false);
                AssertNoAnalyzerFailures(name, "Baseline build", baselineBuild);
                var baselineDocument = await AnalyzerRunner
                    .AnalyzeDocumentAsync(projectCompilation, workload, [baseline])
                    .ConfigureAwait(false);
                AssertNoAnalyzerFailures(name, "Baseline document", baselineDocument);
                var baselineKeys = Keys(baselineBuild);
                // A behavior change between the two builds is not a measurement error, but the
                // comparison then includes different work, so surface it.
                parity = baselineKeys.SequenceEqual(buildKeys)
                    ? " | baseline parity OK"
                    : $" | WARNING baseline reports {baselineKeys.Length} diagnostics, current {buildKeys.Length}";
            }

            Console.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"[OK] {name,-24} trees={workload.Trees.Length,3} diagnostics={buildKeys.Length,4} document={documentKeys.Length,4} actions={currentTelemetry.SyntaxNodeActionsCount}{parity}"));
        }
    }

    /// <summary>
    /// Counts control-analyzer callbacks to prove each benchmark operation runs the analyzer again,
    /// and that reusing a <see cref="CompilationWithAnalyzers"/> would not.
    /// </summary>
    private static async Task AssertNoCacheHitsAsync(Workload workload, Compilation projectCompilation)
    {
        var callbacks = 0;
        var counter = new NoOp4Analyzer(_ => Interlocked.Increment(ref callbacks));

        async Task<int> CountAsync(Func<Task> run)
        {
            var before = Volatile.Read(ref callbacks);
            await run().ConfigureAwait(false);
            return Volatile.Read(ref callbacks) - before;
        }

        var build1 = await CountAsync(() => AnalyzerRunner.BuildAsync(workload, [counter])).ConfigureAwait(false);
        var build2 = await CountAsync(() => AnalyzerRunner.BuildAsync(workload, [counter])).ConfigureAwait(false);
        var document1 =
            await CountAsync(() => AnalyzerRunner.AnalyzeDocumentAsync(projectCompilation, workload, [counter]))
                .ConfigureAwait(false);
        var document2 =
            await CountAsync(() => AnalyzerRunner.AnalyzeDocumentAsync(projectCompilation, workload, [counter]))
                .ConfigureAwait(false);
        if (build1 == 0 || build1 != build2 || document1 == 0 || document1 != document2)
        {
            throw new InvalidOperationException(
                $"{workload.Name}: callbacks per operation changed (build {build1} then {build2}, document {document1} then {document2}).");
        }

        var reused = projectCompilation.WithAnalyzers(
            [counter],
            new CompilationWithAnalyzersOptions(workload.Options, null, concurrentAnalysis: false,
                logAnalyzerExecutionTime: false));
        var model = reused.Compilation.GetSemanticModel(workload.Document);
        var first = await CountAsync(() =>
            reused.GetAnalyzerSemanticDiagnosticsAsync(model, null, CancellationToken.None)).ConfigureAwait(false);
        var second =
            await CountAsync(() => reused.GetAnalyzerSemanticDiagnosticsAsync(model, null, CancellationToken.None))
                .ConfigureAwait(false);
        if (first != document1 || second != 0)
        {
            throw new InvalidOperationException(
                $"{workload.Name}: expected a reused CompilationWithAnalyzers to serve the second request from its cache " +
                $"(callbacks {first} then {second}); revisit the fresh-instance-per-operation design.");
        }
    }

    private static void AssertCompiles(Workload workload)
    {
        // CS8795: [LoggerMessage] partials have no implementation because the generator does not run.
        var errors = workload.CreateCompilation().GetDiagnostics()
            .Where(static d => d.Severity == DiagnosticSeverity.Error && d.Id != "CS8795")
            .Select(static d => $"{d.Id} {d.Location.GetLineSpan()}: {d.GetMessage(CultureInfo.InvariantCulture)}")
            .ToArray();
        if (errors.Length > 0)
        {
            throw new InvalidOperationException(
                $"{workload.Name} does not compile: {string.Join("; ", errors.Take(5))}");
        }
    }

    private static void AssertShape(string workload, string label, AnalyzerTelemetryInfo telemetry,
        int syntaxNodeActions)
    {
        if (!telemetry.Concurrent ||
            telemetry.CompilationStartActionsCount != 1 ||
            telemetry.SyntaxNodeActionsCount != syntaxNodeActions ||
            telemetry.SyntaxTreeActionsCount != 0 ||
            telemetry.SemanticModelActionsCount != 0 ||
            telemetry.OperationActionsCount != 0 ||
            telemetry.SymbolActionsCount != 0)
        {
            throw new InvalidOperationException(
                $"{workload}: unexpected {label} telemetry shape (concurrent={telemetry.Concurrent}, " +
                $"compilationStart={telemetry.CompilationStartActionsCount}, syntaxNode={telemetry.SyntaxNodeActionsCount}, " +
                $"expected syntaxNode={syntaxNodeActions}).");
        }
    }

    internal static void AssertNoAnalyzerFailures(
        string workload,
        string label,
        ImmutableArray<Diagnostic> diagnostics)
    {
        if (diagnostics.FirstOrDefault(static d => d.Id == "AD0001") is { } crash)
        {
            throw new InvalidOperationException(
                $"{workload} ({label}): analyzer threw: {crash.GetMessage(CultureInfo.InvariantCulture)}");
        }
    }

    private static string[] Keys(ImmutableArray<Diagnostic> diagnostics) =>
        diagnostics
            .Where(static d => d.Id.StartsWith("AASL", StringComparison.Ordinal))
            .Select(static d =>
                $"{d.Id}:{d.Location.SourceTree?.FilePath}:{d.Location.SourceSpan.Start}:{d.Location.SourceSpan.Length}:{d.GetMessage(CultureInfo.InvariantCulture)}")
            .Order(StringComparer.Ordinal)
            .ToArray();
}
