using System.Globalization;

using BenchmarkDotNet.Columns;
using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Filters;
using BenchmarkDotNet.Reports;
using BenchmarkDotNet.Running;

namespace Alexaka1.Analyzers.StructuredLogging.Benchmarks;

public static class Program
{
    public static int Main(string[] args)
    {
        var verify = false;
        var telemetry = false;
        var warmup = 10;
        var iterations = 30;
        string? baselinePath = null;
        var bdnArgs = new List<string>(args.Length);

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
                case "--baseline":
                    if (i + 1 >= args.Length)
                    {
                        Console.Error.WriteLine("Missing path after --baseline.");
                        return 1;
                    }

                    baselinePath = args[++i];
                    break;
                case "--warmup":
                    if (i + 1 >= args.Length ||
                        !int.TryParse(args[++i], NumberStyles.Integer, CultureInfo.InvariantCulture, out warmup))
                    {
                        Console.Error.WriteLine("Invalid integer after --warmup.");
                        return 1;
                    }

                    break;
                case "--iterations":
                    if (i + 1 >= args.Length ||
                        !int.TryParse(args[++i], NumberStyles.Integer, CultureInfo.InvariantCulture, out iterations))
                    {
                        Console.Error.WriteLine("Invalid integer after --iterations.");
                        return 1;
                    }

                    break;
                case "--bench-help":
                    PrintUsage();
                    return 0;
                default:
                    bdnArgs.Add(args[i]);
                    break;
            }
        }

        if (baselinePath is not null)
        {
            var fullPath = Path.GetFullPath(baselinePath);
            if (!File.Exists(fullPath))
            {
                Console.Error.WriteLine($"Baseline analyzer assembly not found: {fullPath}");
                return 1;
            }

            // Inherited by BenchmarkDotNet child benchmark processes.
            Environment.SetEnvironmentVariable(AnalyzerLoader.BaselineEnvVar, fullPath);
        }

        if (verify)
        {
            TelemetryRunner.Verify();
            return 0;
        }

        if (telemetry)
        {
            TelemetryRunner.RunTelemetry(warmup, iterations);
            return 0;
        }

        var hasBaseline = AnalyzerLoader.GetConfiguredBaselinePath() is not null;
        var config = DefaultConfig.Instance
            .WithSummaryStyle(SummaryStyle.Default.WithRatioStyle(RatioStyle.Trend));

        if (!hasBaseline)
        {
            config = config.AddFilter(new SimpleFilter(static benchmarkCase =>
                !string.Equals(benchmarkCase.Descriptor.WorkloadMethod.Name, nameof(FreshCompilationBenchmarks.Baseline), StringComparison.Ordinal)));
        }

        if (bdnArgs.Count == 0)
        {
            bdnArgs.Add("--filter");
            bdnArgs.Add("*");
        }

        BenchmarkSwitcher.FromAssembly(typeof(Program).Assembly).Run(bdnArgs.ToArray(), config);
        return 0;
    }

    private static void PrintUsage()
    {
        Console.WriteLine(
            """
            Structured Logging Analyzer Benchmarks

            Usage:
              dotnet run --project bench/Alexaka1.Analyzers.StructuredLogging.Benchmarks -c Release -- [options] [BenchmarkDotNet args]

            Options:
              --baseline <dll>     Path to a baseline Alexaka1.Analyzers.StructuredLogging.dll
                                   (can also be set via AASL_BASELINE_ANALYZER).
              --verify             Verify assembly isolation, telemetry shape, and diagnostic parity.
              --telemetry          Measure warmed interleaved AnalyzerTelemetryInfo.ExecutionTime.
              --warmup <n>         Warmup iterations for --telemetry (default: 10).
              --iterations <n>     Measured iterations for --telemetry (default: 30).
              --bench-help         Show this help text.

            All other arguments (such as --filter, --job, --exporters) are forwarded to BenchmarkDotNet.
            """);
    }
}
