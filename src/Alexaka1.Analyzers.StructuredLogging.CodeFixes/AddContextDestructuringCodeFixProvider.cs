using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Alexaka1.Analyzers.StructuredLogging.CodeFixes;

[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(AddContextDestructuringCodeFixProvider))]
[Shared]
public sealed class AddContextDestructuringCodeFixProvider : CodeFixProvider
{
    public override ImmutableArray<string> FixableDiagnosticIds =>
        ImmutableArray.Create(DiagnosticIds.ComplexObjectInContextShouldBeDestructured);

    private static readonly FixAllProvider FixAll = new FileFixAllProvider(FixAllAsync);

    public override FixAllProvider GetFixAllProvider() => FixAll;

    public override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        var root = await context.Document.GetSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);
        if (root is null)
        {
            return;
        }

        foreach (var diagnostic in context.Diagnostics)
        {
            if (FindInvocation(root, diagnostic) is null)
            {
                continue;
            }

            context.RegisterCodeFix(
                CodeAction.Create(
                    "Destructure context property",
                    ct => ApplyAsync(context.Document, diagnostic, ct),
                    nameof(AddContextDestructuringCodeFixProvider)),
                diagnostic);
        }
    }

    private static async Task<Document> ApplyAsync(
        Document document,
        Diagnostic diagnostic,
        CancellationToken cancellationToken)
    {
        var root = await document.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false);
        if (root is null)
        {
            return document;
        }

        var invocation = FindInvocation(root, diagnostic);
        return invocation is null
            ? document
            : document.WithSyntaxRoot(root.ReplaceNode(invocation, Destructure(invocation)));
    }

    private static async Task<Document?> FixAllAsync(
        FixAllContext context,
        Document document,
        ImmutableArray<Diagnostic> diagnostics)
    {
        var root = await document.GetSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);
        if (root is null || context.CodeActionEquivalenceKey != nameof(AddContextDestructuringCodeFixProvider))
        {
            return null;
        }

        var invocations = new HashSet<InvocationExpressionSyntax>();
        foreach (var diagnostic in diagnostics)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (FindInvocation(root, diagnostic) is { } invocation)
            {
                invocations.Add(invocation);
            }
        }

        if (invocations.Count == 0)
        {
            return null;
        }

        // Whether BatchFixer also fixes a call in an argument of another one depends on how Roslyn compares the trees.
        if (invocations.Any(call => call.Ancestors().OfType<ArgumentListSyntax>()
                .Any(list => list.Parent is InvocationExpressionSyntax outer && invocations.Contains(outer))))
        {
            return await FixWithBatchFixerAsync(context, document, diagnostics).ConfigureAwait(false);
        }

        return document.WithSyntaxRoot(new Rewriter(invocations, context.CancellationToken).Visit(root)!);
    }

    private static async Task<Document?> FixWithBatchFixerAsync(
        FixAllContext context,
        Document document,
        ImmutableArray<Diagnostic> diagnostics)
    {
        var action = await WellKnownFixAllProviders.BatchFixer.GetFixAsync(new FixAllContext(
            document,
            context.CodeFixProvider,
            FixAllScope.Document,
            context.CodeActionEquivalenceKey,
            context.DiagnosticIds,
            new FileDiagnostics(diagnostics),
            context.CancellationToken)).ConfigureAwait(false);
        var operations = await action!.GetOperationsAsync(context.CancellationToken).ConfigureAwait(false);
        return operations.OfType<ApplyChangesOperation>().Single().ChangedSolution.GetDocument(document.Id);
    }

    // SyntaxNode.ReplaceNodes compares each node with each replaced span, and cannot be cancelled.
    private sealed class Rewriter : CSharpSyntaxRewriter
    {
        private readonly HashSet<InvocationExpressionSyntax> _invocations;
        private readonly CancellationToken _cancellationToken;
        private readonly HashSet<SyntaxNode> _path = [];

        public Rewriter(HashSet<InvocationExpressionSyntax> invocations, CancellationToken cancellationToken)
        {
            _invocations = invocations;
            _cancellationToken = cancellationToken;
            foreach (var invocation in invocations)
            {
                for (SyntaxNode? node = invocation; node is not null && _path.Add(node); node = node.Parent)
                {
                }
            }
        }

        public override SyntaxNode? Visit(SyntaxNode? node)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            if (node is null || !_path.Contains(node))
            {
                return node;
            }

            var visited = base.Visit(node);
            return node is InvocationExpressionSyntax invocation && _invocations.Contains(invocation)
                ? Destructure((InvocationExpressionSyntax)visited!)
                : visited;
        }
    }

    private sealed class FileDiagnostics(ImmutableArray<Diagnostic> diagnostics) : FixAllContext.DiagnosticProvider
    {
        public override Task<IEnumerable<Diagnostic>> GetDocumentDiagnosticsAsync(
            Document document, CancellationToken cancellationToken) =>
            Task.FromResult<IEnumerable<Diagnostic>>(diagnostics);

        public override Task<IEnumerable<Diagnostic>> GetProjectDiagnosticsAsync(
            Project project, CancellationToken cancellationToken) =>
            Task.FromResult<IEnumerable<Diagnostic>>([]);

        public override Task<IEnumerable<Diagnostic>> GetAllDiagnosticsAsync(
            Project project, CancellationToken cancellationToken) =>
            Task.FromResult<IEnumerable<Diagnostic>>(diagnostics);
    }

    // The host formats the new tokens with the user's settings, because their trivia is elastic.
    private static InvocationExpressionSyntax Destructure(InvocationExpressionSyntax invocation)
    {
        var value = invocation.ArgumentList.Arguments[1];
        var destructure = SyntaxFactory.Argument(
                SyntaxFactory.NameColon(SyntaxFactory.IdentifierName("destructureObjects")),
                default,
                SyntaxFactory.LiteralExpression(SyntaxKind.TrueLiteralExpression))
            .WithLeadingTrivia(SyntaxFactory.Space)
            .WithTrailingTrivia(value.GetTrailingTrivia());
        return invocation.WithArgumentList(invocation.ArgumentList.WithArguments(
            invocation.ArgumentList.Arguments.Replace(value, value.WithoutTrailingTrivia()).Add(destructure)));
    }

    private static InvocationExpressionSyntax? FindInvocation(SyntaxNode root, Diagnostic diagnostic)
    {
        var invocation = root.FindNode(diagnostic.Location.SourceSpan, getInnermostNodeForTie: true)
            .FirstAncestorOrSelf<InvocationExpressionSyntax>();
        return invocation?.ArgumentList is { Arguments.Count: 2, ContainsDiagnostics: false } ? invocation : null;
    }
}
