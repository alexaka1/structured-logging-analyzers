using System.Globalization;

using BenchmarkDotNet.Columns;
using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Filters;
using BenchmarkDotNet.Jobs;
using BenchmarkDotNet.Reports;
using BenchmarkDotNet.Running;

namespace Alexaka1.Analyzers.StructuredLogging.Benchmarks;

public static class Program
{
    public static async Task<int> Main(string[] args)
    {
        var verify = false;
        var telemetry = false;
        var warmup = 10;
        var iterations = 30;
        string? baselinePath = null;
        var benchmarkArgs = new List<string>(args.Length);

        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--verify":
                    verify = true;
                    break;
                case "--telemetry":
                    telemetry = true;
                    break;
                case "--baseline" when i + 1 < args.Length:
                    baselinePath = Path.GetFullPath(args[++i]);
                    break;
                case "--warmup" when i + 1 < args.Length &&
                                     int.TryParse(args[i + 1], NumberStyles.None, CultureInfo.InvariantCulture,
                                         out warmup):
                    i++;
                    break;
                case "--iterations" when i + 1 < args.Length &&
                                         int.TryParse(args[i + 1], NumberStyles.None, CultureInfo.InvariantCulture,
                                             out iterations) &&
                                         iterations >= 30:
                    i++;
                    break;
                case "--baseline" or "--warmup" or "--iterations":
                    Console.Error.WriteLine($"Invalid value for {args[i]}. Run with --bench-help for usage.");
                    return 1;
                case "--bench-help":
                    PrintUsage();
                    return 0;
                default:
                    benchmarkArgs.Add(args[i]);
                    break;
            }
        }

        if (baselinePath is not null)
        {
            if (!File.Exists(baselinePath))
            {
                Console.Error.WriteLine($"Baseline analyzer assembly not found: {baselinePath}");
                return 1;
            }

            if (AnalyzerLoader.ReadMvid(baselinePath) == AnalyzerLoader.ReadMvid(AnalyzerLoader.CurrentPath))
            {
                Console.Error.WriteLine($"Baseline '{baselinePath}' is the same build as the current analyzer.");
                return 1;
            }
        }

        // Always overwrite, so a stale value from the shell cannot select a baseline implicitly.
        Environment.SetEnvironmentVariable(AnalyzerLoader.BaselineEnvVar, baselinePath);

        if (verify)
        {
            await Verifier.RunAsync().ConfigureAwait(false);
            return 0;
        }

        if (telemetry)
        {
            await TelemetryRunner.RunAsync(warmup, iterations).ConfigureAwait(false);
            return 0;
        }

        // Operations take milliseconds to seconds. A fixed, modest iteration count keeps a full
        // run near ten minutes; BenchmarkDotNet's pilot still picks invocations per iteration.
        var config = DefaultConfig.Instance
            .AddJob(Job.Default.WithWarmupCount(5).WithIterationCount(20))
            .WithSummaryStyle(SummaryStyle.Default.WithRatioStyle(RatioStyle.Trend));
        if (baselinePath is null)
        {
            config = config.AddFilter(new SimpleFilter(static benchmarkCase =>
                benchmarkCase.Descriptor.WorkloadMethod.Name != nameof(AnalyzerBenchmarks.Baseline)));
        }

        if (benchmarkArgs.Count == 0)
        {
            benchmarkArgs.AddRange(["--filter", "*"]);
        }

        var summaries = BenchmarkSwitcher.FromAssembly(typeof(Program).Assembly).Run([.. benchmarkArgs], config);
        return summaries.Any(static summary =>
            summary.HasCriticalValidationErrors || summary.Reports.Any(static r => !r.Success))
            ? 1
            : 0;
    }

    private static void PrintUsage()
    {
        Console.WriteLine(
            """
            Structured Logging Analyzer Benchmarks

            Usage:
              dotnet run --project bench/Alexaka1.Analyzers.StructuredLogging.Benchmarks -c Release -- [options] [BenchmarkDotNet args]

            Options:
              --baseline <dll>     Baseline Alexaka1.Analyzers.StructuredLogging.dll to compare against.
              --verify             Check workloads, telemetry shape, cache avoidance, and diagnostic parity.
              --telemetry          Sample AnalyzerTelemetryInfo.ExecutionTime instead of running BenchmarkDotNet.
              --warmup <n>         Warmup rounds for --telemetry (default: 10).
              --iterations <n>     Measured rounds for --telemetry, at least 30 (default: 30).
              --bench-help         Show this help text.

            Other arguments (such as --filter or --exporters) go to BenchmarkDotNet.
            """);
    }
}
