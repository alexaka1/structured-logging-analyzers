using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.Text;

namespace Alexaka1.Analyzers.StructuredLogging.CodeFixes;

[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(RemoveTrailingPeriodCodeFixProvider))]
[Shared]
public sealed class RemoveTrailingPeriodCodeFixProvider : CodeFixProvider
{
    public override ImmutableArray<string> FixableDiagnosticIds =>
        ImmutableArray.Create(DiagnosticIds.LogMessageIsSentence);

    public override FixAllProvider GetFixAllProvider() => WellKnownFixAllProviders.BatchFixer;

    public override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        var root = await context.Document.GetSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);
        if (root is null)
        {
            return;
        }

        foreach (var diagnostic in context.Diagnostics)
        {
            if (diagnostic.Properties.TryGetValue(FixProperties.AllowRewrite, out var allow) &&
                string.Equals(allow, "false", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!TryGetChange(root, diagnostic, out _))
            {
                continue;
            }

            context.RegisterCodeFix(
                CodeAction.Create(
                    "Remove period",
                    ct => ApplyAsync(context.Document, diagnostic, ct),
                    nameof(RemoveTrailingPeriodCodeFixProvider)),
                diagnostic);
        }
    }

    private static async Task<Document> ApplyAsync(Document document, Diagnostic diagnostic,
        CancellationToken cancellationToken)
    {
        var root = await document.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false);
        if (root is null || !TryGetChange(root, diagnostic, out var change))
        {
            return document;
        }

        var text = await document.GetTextAsync(cancellationToken).ConfigureAwait(false);
        return document.WithText(text.WithChanges(change));
    }

    private static bool TryGetChange(SyntaxNode root, Diagnostic diagnostic, out TextChange change)
    {
        var span = diagnostic.Location.SourceSpan;
        if (span.Length == 1 && root.SyntaxTree.GetText()[span.Start] == '.')
        {
            return TemplateTextRemoval.TryCreate(root, span, out change);
        }

        change = default;
        return false;
    }
}
