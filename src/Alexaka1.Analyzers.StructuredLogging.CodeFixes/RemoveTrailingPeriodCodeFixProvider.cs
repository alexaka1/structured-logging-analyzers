using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.Text;

namespace Alexaka1.Analyzers.StructuredLogging.CodeFixes;

[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(RemoveTrailingPeriodCodeFixProvider))]
[Shared]
public sealed class RemoveTrailingPeriodCodeFixProvider : CodeFixProvider
{
    public override ImmutableArray<string> FixableDiagnosticIds =>
        ImmutableArray.Create(DiagnosticIds.LogMessageIsSentence);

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
            if (diagnostic.Properties.TryGetValue(FixProperties.AllowRewrite, out var allow) &&
                string.Equals(allow, "false", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!TryGetChange(root, diagnostic, out var change))
            {
                continue;
            }

            context.RegisterCodeFix(
                new TextEditAction(
                    "Remove period",
                    nameof(RemoveTrailingPeriodCodeFixProvider),
                    context.Document,
                    change),
                diagnostic);
        }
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
