using System.Collections.Immutable;
using System.Reflection;
using System.Runtime.Loader;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Alexaka1.Analyzers.StructuredLogging.Benchmarks;

internal static class AnalyzerLoader
{
    public const string BaselineEnvVar = "AASL_BASELINE_ANALYZER";

    private const string AnalyzerAssemblyName = "Alexaka1.Analyzers.StructuredLogging";
    private const string AnalyzerTypeName = "Alexaka1.Analyzers.StructuredLogging.StructuredLoggingAnalyzer";

    public static string CurrentAssemblyPath => typeof(StructuredLoggingAnalyzer).Assembly.Location;

    public static string? GetConfiguredBaselinePath()
    {
        var path = Environment.GetEnvironmentVariable(BaselineEnvVar);
        return string.IsNullOrWhiteSpace(path) ? null : Path.GetFullPath(path);
    }

    public static DiagnosticAnalyzer LoadCurrent(string contextName = "CurrentAnalyzerALC")
    {
        return LoadFromPath(CurrentAssemblyPath, contextName);
    }

    public static DiagnosticAnalyzer? TryLoadBaseline(string contextName = "BaselineAnalyzerALC")
    {
        var baselinePath = GetConfiguredBaselinePath();
        if (baselinePath is null)
        {
            return null;
        }

        if (!File.Exists(baselinePath))
        {
            throw new FileNotFoundException(
                $"Baseline analyzer assembly specified by {BaselineEnvVar} was not found.",
                baselinePath);
        }

        var currentPath = Path.GetFullPath(CurrentAssemblyPath);
        if (string.Equals(baselinePath, currentPath, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                $"Baseline analyzer path '{baselinePath}' points to the same assembly as the current build. " +
                "Build the baseline ref in a separate worktree or output directory first.");
        }

        return LoadFromPath(baselinePath, contextName);
    }

    public static DiagnosticAnalyzer LoadFromPath(string dllPath, string contextName)
    {
        var fullPath = Path.GetFullPath(dllPath);
        if (!File.Exists(fullPath))
        {
            throw new FileNotFoundException("Analyzer assembly not found.", fullPath);
        }

        var alc = new IsolatedAnalyzerLoadContext(contextName, fullPath);
        var assembly = alc.LoadFromAssemblyPath(fullPath);
        var type = assembly.GetType(AnalyzerTypeName, throwOnError: true)
                   ?? throw new InvalidOperationException($"Could not locate '{AnalyzerTypeName}' in '{fullPath}'.");
        return (DiagnosticAnalyzer)(Activator.CreateInstance(type)
                                    ?? throw new InvalidOperationException($"Could not instantiate '{AnalyzerTypeName}'."));
    }

    private sealed class IsolatedAnalyzerLoadContext : AssemblyLoadContext
    {
        private readonly string _dllPath;

        public IsolatedAnalyzerLoadContext(string name, string dllPath)
            : base(name, isCollectible: false)
        {
            _dllPath = dllPath;
        }

        protected override Assembly? Load(AssemblyName assemblyName)
        {
            if (string.Equals(assemblyName.Name, AnalyzerAssemblyName, StringComparison.OrdinalIgnoreCase))
            {
                return LoadFromAssemblyPath(_dllPath);
            }

            // Fall back to the default context so Roslyn and runtime types are shared.
            return null;
        }
    }
}

/// <summary>
/// No-op analyzer matching the exact registration shape of <see cref="StructuredLoggingAnalyzer"/>
/// (one compilation-start action and four syntax-node actions) so benchmarks can separate
/// Roslyn driver overhead from analyzer work.
/// </summary>
internal sealed class NoOp4Analyzer : DiagnosticAnalyzer
{
    public static readonly NoOp4Analyzer Instance = new();

    private static readonly DiagnosticDescriptor DummyDescriptor = new(
        "NOOP0001",
        "No-op benchmark control",
        "No-op benchmark control",
        "Benchmark",
        DiagnosticSeverity.Info,
        isEnabledByDefault: true);

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(DummyDescriptor);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(
            GeneratedCodeAnalysisFlags.Analyze | GeneratedCodeAnalysisFlags.ReportDiagnostics);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(static start =>
        {
            start.RegisterSyntaxNodeAction(static _ => { }, SyntaxKind.InvocationExpression);
            start.RegisterSyntaxNodeAction(static _ => { }, SyntaxKind.MethodDeclaration);
            start.RegisterSyntaxNodeAction(static _ => { }, SyntaxKind.ConstructorDeclaration);
            start.RegisterSyntaxNodeAction(
                static _ => { },
                SyntaxKind.ClassDeclaration,
                SyntaxKind.StructDeclaration,
                SyntaxKind.RecordDeclaration,
                SyntaxKind.RecordStructDeclaration);
        });
    }
}
