using System.Collections.Immutable;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Alexaka1.Analyzers.StructuredLogging.Benchmarks;

/// <summary>
/// Control analyzer with the structured logging analyzer's full registration shape: one
/// compilation-start action and four syntax-node actions. Registering syntax-node actions makes
/// Roslyn bind and raise compilation events, so this floor carries the compiler and driver cost
/// an analyzer of this shape cannot avoid.
/// </summary>
internal sealed class NoOp4Analyzer(Action<SyntaxNodeAnalysisContext> onNode) : DiagnosticAnalyzer
{
    private static readonly DiagnosticDescriptor Descriptor = new(
        "NOOP0001",
        "No-op benchmark control",
        "No-op benchmark control",
        "Benchmark",
        DiagnosticSeverity.Info,
        isEnabledByDefault: true);

    public NoOp4Analyzer()
        : this(static _ => { })
    {
    }

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Descriptor];

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(
            GeneratedCodeAnalysisFlags.Analyze | GeneratedCodeAnalysisFlags.ReportDiagnostics);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            start.RegisterSyntaxNodeAction(onNode, SyntaxKind.InvocationExpression);
            start.RegisterSyntaxNodeAction(onNode, SyntaxKind.MethodDeclaration);
            start.RegisterSyntaxNodeAction(onNode, SyntaxKind.ConstructorDeclaration);
            start.RegisterSyntaxNodeAction(
                onNode,
                SyntaxKind.ClassDeclaration,
                SyntaxKind.StructDeclaration,
                SyntaxKind.RecordDeclaration,
                SyntaxKind.RecordStructDeclaration);
        });
    }
}
