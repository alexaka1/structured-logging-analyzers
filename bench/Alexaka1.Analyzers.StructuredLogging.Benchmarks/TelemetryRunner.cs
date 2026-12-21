using System.Globalization;

using Microsoft.CodeAnalysis.Diagnostics;

namespace Alexaka1.Analyzers.StructuredLogging.Benchmarks;

/// <summary>
/// Samples <c>AnalyzerTelemetryInfo.ExecutionTime</c>: wall time inside the analyzer's callbacks,
/// including any binding its semantic-model queries trigger, and excluding compiler and driver work.
/// Analyzers are interleaved with a rotating order so drift on a busy machine hits each one equally.
/// </summary>
internal static class TelemetryRunner
{
    public static async Task RunAsync(int warmup, int iterations)
    {
        var analyzers = new List<(string Name, DiagnosticAnalyzer Analyzer)> { ("NoOp4", new NoOp4Analyzer()) };
        if (AnalyzerLoader.BaselinePath is not null)
        {
            analyzers.Add(("Baseline", AnalyzerLoader.LoadBaseline()));
        }

        analyzers.Add(("Current", AnalyzerLoader.LoadCurrent()));

        foreach (var documentOnly in new[] { false, true })
        {
            Console.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"## {(documentOnly ? "IdeDocument" : "Compilation")}: median ms (mean ± 95% CI), warmup={warmup}, n={iterations}"));
            Console.WriteLine();
            Console.WriteLine("| Workload | " + string.Join(" | ", analyzers.Select(static a => a.Name)) +
                              (analyzers.Count == 3 ? " | Baseline/Current |" : " |"));
            Console.WriteLine("|---|" +
                              string.Concat(
                                  Enumerable.Repeat("---:|", analyzers.Count + (analyzers.Count == 3 ? 1 : 0))));

            foreach (var name in Workloads.Names)
            {
                var workload = Workloads.Create(name);
                var projectCompilation = workload.CreateCompilation();
                var samples = analyzers.Select(_ => new double[iterations]).ToArray();

                for (var i = -warmup; i < iterations; i++)
                {
                    for (var offset = 0; offset < analyzers.Count; offset++)
                    {
                        var index = (Math.Abs(i) + offset) % analyzers.Count;
                        // Compilation mode starts from a new compilation like a build; document mode
                        // reuses the project compilation like an IDE snapshot.
                        var compilation = documentOnly ? projectCompilation : workload.CreateCompilation();
                        var (diagnostics, telemetry) = await AnalyzerRunner
                            .MeasureAsync(compilation, workload, analyzers[index].Analyzer, documentOnly)
                            .ConfigureAwait(false);
                        Verifier.AssertNoAnalyzerFailures(name, analyzers[index].Name, diagnostics);
                        if (i >= 0)
                        {
                            samples[index][i] = telemetry.ExecutionTime.TotalMilliseconds;
                        }
                    }
                }

                var stats = samples.Select(Stats.From).ToArray();
                var row = string.Join(
                    " | ",
                    stats.Select(static s =>
                        string.Create(CultureInfo.InvariantCulture, $"{s.Median:F3} ({s.Mean:F3} ± {s.Ci95:F3})")));
                var ratio = analyzers.Count == 3
                    ? string.Create(CultureInfo.InvariantCulture, $" | {stats[1].Median / stats[2].Median:F2}x |")
                    : " |";
                Console.WriteLine($"| {name} | {row}{ratio}");
            }

            Console.WriteLine();
        }
    }

    private readonly record struct Stats(double Median, double Mean, double Ci95)
    {
        public static Stats From(double[] values)
        {
            var sorted = values.Order().ToArray();
            var n = sorted.Length;
            var median = n % 2 == 1 ? sorted[n / 2] : 0.5 * (sorted[(n / 2) - 1] + sorted[n / 2]);
            var mean = sorted.Average();
            var stdDev = Math.Sqrt(sorted.Sum(v => (v - mean) * (v - mean)) / (n - 1));
            // Normal approximation; Program requires n >= 30, where it is within 5% of Student's t.
            return new Stats(median, mean, 1.96 * stdDev / Math.Sqrt(n));
        }
    }
}
