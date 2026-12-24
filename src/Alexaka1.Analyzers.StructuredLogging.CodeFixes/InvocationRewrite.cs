using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Alexaka1.Analyzers.StructuredLogging.CodeFixes;

/// <summary>A proposed rewrite of a logging call that still has to bind.</summary>
internal sealed class InvocationRewrite(
    InvocationExpressionSyntax original,
    InvocationExpressionSyntax rewritten,
    Func<RewrittenInvocation, CancellationToken, TextChange[]?> getChanges)
{
    public InvocationExpressionSyntax Original { get; } = original;

    public InvocationExpressionSyntax Rewritten { get; } = rewritten;

    public MemberDeclarationSyntax? Member { get; } = original.FirstAncestorOrSelf<MemberDeclarationSyntax>();

    /// <summary>The code whose errors and types this rewrite can affect. Global statements share their locals.</summary>
    public TextSpan IndependentSpan =>
        Member is null or GlobalStatementSyntax ? Original.SyntaxTree.GetRoot().FullSpan : Member.Span;

    /// <summary>The changes to the original text, or null when the bound call does not mean the same.</summary>
    public TextChange[]? GetChanges(RewrittenInvocation bound, CancellationToken cancellationToken) =>
        getChanges(bound, cancellationToken);
}
