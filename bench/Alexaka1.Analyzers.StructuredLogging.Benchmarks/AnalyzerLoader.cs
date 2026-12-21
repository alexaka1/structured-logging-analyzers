using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Runtime.Loader;

using Microsoft.CodeAnalysis.Diagnostics;

namespace Alexaka1.Analyzers.StructuredLogging.Benchmarks;

/// <summary>
/// Loads the current and baseline analyzers the same way: each into its own
/// <see cref="AssemblyLoadContext"/>, sharing Roslyn and runtime types with the default context.
/// The benchmark never references analyzer types directly, so the default context never loads
/// the current build and neither copy can share static state with the other.
/// </summary>
internal static class AnalyzerLoader
{
    // Set by Program after validating --baseline; BenchmarkDotNet child processes inherit it.
    public const string BaselineEnvVar = "AASL_BENCHMARK_BASELINE_ANALYZER";

    private const string AnalyzerAssemblyName = "Alexaka1.Analyzers.StructuredLogging";
    private const string AnalyzerTypeName = "Alexaka1.Analyzers.StructuredLogging.StructuredLoggingAnalyzer";

    public static string CurrentPath { get; } = Path.Combine(AppContext.BaseDirectory, AnalyzerAssemblyName + ".dll");

    public static string? BaselinePath => Environment.GetEnvironmentVariable(BaselineEnvVar);

    public static DiagnosticAnalyzer LoadCurrent() => Load(CurrentPath, "Current");

    public static DiagnosticAnalyzer LoadBaseline() =>
        Load(BaselinePath ?? throw new InvalidOperationException("Baseline benchmark requires --baseline <dll>."),
            "Baseline");

    public static Guid ReadMvid(string path)
    {
        using var reader = new PEReader(File.OpenRead(path));
        var metadata = reader.GetMetadataReader();
        return metadata.GetGuid(metadata.GetModuleDefinition().Mvid);
    }

    private static DiagnosticAnalyzer Load(string path, string contextName)
    {
        var context = new IsolatedAnalyzerLoadContext(contextName, path);
        var type = context.LoadFromAssemblyPath(path).GetType(AnalyzerTypeName, throwOnError: true)!;
        return (DiagnosticAnalyzer)Activator.CreateInstance(type)!;
    }

    private sealed class IsolatedAnalyzerLoadContext(string name, string path) : AssemblyLoadContext(name)
    {
        // Returning null for everything else falls back to the default context, so Roslyn types are shared.
        protected override Assembly? Load(AssemblyName assemblyName) =>
            string.Equals(assemblyName.Name, AnalyzerAssemblyName, StringComparison.Ordinal)
                ? LoadFromAssemblyPath(path)
                : null;
    }
}
