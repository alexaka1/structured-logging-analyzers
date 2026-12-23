using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Alexaka1.Analyzers.StructuredLogging.CodeFixes;

/// <summary>
/// A rewritten invocation bound in an updated copy of its tree. Speculative binding is not enough: Roslyn
/// throws for <c>.Method(...)</c> without its <c>receiver?</c>.
/// </summary>
internal readonly struct RewrittenInvocation
{
    private RewrittenInvocation(SemanticModel model, InvocationExpressionSyntax syntax, IMethodSymbol method)
    {
        Model = model;
        Syntax = syntax;
        Method = method;
    }

    public SemanticModel Model { get; }

    public InvocationExpressionSyntax Syntax { get; }

    public IMethodSymbol Method { get; }

    public static RewrittenInvocation? Bind(
        SemanticModel model,
        InvocationExpressionSyntax original,
        InvocationExpressionSyntax rewritten,
        CancellationToken cancellationToken)
    {
        // Parses the text again: `a < b, c > (d)` becomes a call to the generic method `a<b, c>`.
        var tree = original.SyntaxTree;
        var text = tree.GetText(cancellationToken).WithChanges(
            new TextChange(original.FullSpan, rewritten.ToFullString()));
        var updatedTree = tree.WithChangedText(text);
        var updatedModel = model.Compilation.ReplaceSyntaxTree(tree, updatedTree).GetSemanticModel(updatedTree);
        var syntax = updatedTree.GetRoot(cancellationToken).FindToken(original.SpanStart).Parent?
            .AncestorsAndSelf().OfType<InvocationExpressionSyntax>()
            .FirstOrDefault(node => node.SpanStart == original.SpanStart &&
                                    SyntaxFactory.AreEquivalent(node, rewritten));
        return syntax is not null &&
               updatedModel.GetSymbolInfo(syntax, cancellationToken).Symbol is IMethodSymbol method &&
               // A used result must keep its type: later code can depend on it.
               (original.Parent is ExpressionStatementSyntax ||
                method.ReturnType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) ==
                model.GetTypeInfo(original, cancellationToken).Type?
                    .ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)) &&
               CountErrors(updatedModel, syntax, cancellationToken) <= CountErrors(model, original, cancellationToken)
            ? new RewrittenInvocation(updatedModel, syntax, method)
            : null;
    }

    private static int CountErrors(
        SemanticModel model,
        InvocationExpressionSyntax invocation,
        CancellationToken cancellationToken) =>
        model.GetDiagnostics(invocation.FirstAncestorOrSelf<MemberDeclarationSyntax>()?.Span, cancellationToken)
            .Count(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);

    /// <summary>
    /// True when the last value became the whole params array instead of its only element,
    /// as in <c>LogInformation("{Names}", names)</c> with a <c>string[]</c>, or a lone <c>null</c>.
    /// </summary>
    public bool ReplacesParamsArray(CancellationToken cancellationToken)
    {
        var parameters = Method.Parameters;
        var arguments = Syntax.ArgumentList.Arguments;
        if (parameters.Length == 0 ||
            !parameters[parameters.Length - 1].IsParams ||
            arguments.Count != parameters.Length)
        {
            return false;
        }

        var type = Model.GetTypeInfo(arguments[arguments.Count - 1].Expression, cancellationToken).Type;
        return type is null ||
               ((CSharpCompilation)Model.Compilation)
               .ClassifyConversion(type, parameters[parameters.Length - 1].Type).IsImplicit;
    }
}
