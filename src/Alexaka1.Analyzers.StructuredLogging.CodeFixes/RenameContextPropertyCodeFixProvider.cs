using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Alexaka1.Analyzers.StructuredLogging.CodeFixes;

[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(RenameContextPropertyCodeFixProvider))]
[Shared]
public sealed class RenameContextPropertyCodeFixProvider : CodeFixProvider
{
    public override ImmutableArray<string> FixableDiagnosticIds =>
        ImmutableArray.Create(DiagnosticIds.InconsistentContextPropertyNaming);

    public override FixAllProvider GetFixAllProvider() => FileFixAllProvider.TextEdits;

    public override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        var root = await context.Document.GetSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);
        if (root is null)
        {
            return;
        }

        foreach (var diagnostic in context.Diagnostics)
        {
            if (!diagnostic.Properties.TryGetValue(FixProperties.SuggestedName, out var suggested) ||
                string.IsNullOrEmpty(suggested) ||
                FindNameLiteral(root, diagnostic) is not { } literal)
            {
                continue;
            }

            context.RegisterCodeFix(
                new TextEditAction(
                    $"Rename property to '{suggested}'",
                    nameof(RenameContextPropertyCodeFixProvider),
                    context.Document,
                    new TextChange(literal.Token.Span, SyntaxFactory.Literal(suggested!).Text)),
                diagnostic);
        }
    }

    private static LiteralExpressionSyntax? FindNameLiteral(SyntaxNode root, Diagnostic diagnostic)
    {
        var node = root.FindNode(diagnostic.Location.SourceSpan, getInnermostNodeForTie: true);
        var argument = node.FirstAncestorOrSelf<ArgumentSyntax>();
        return argument?.Expression is LiteralExpressionSyntax literal &&
               literal.IsKind(SyntaxKind.StringLiteralExpression)
            ? literal
            : null;
    }
}
