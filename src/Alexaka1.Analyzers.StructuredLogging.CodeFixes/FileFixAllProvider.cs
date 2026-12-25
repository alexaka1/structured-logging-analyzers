using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.Text;

namespace Alexaka1.Analyzers.StructuredLogging.CodeFixes;

/// <summary>
/// Gives the same result as <see cref="WellKnownFixAllProviders.BatchFixer" />, which builds and compares a
/// copy of the whole file for each fix, but changes each file once.
/// </summary>
internal sealed class FileFixAllProvider(
    Func<FixAllContext, Document, ImmutableArray<Diagnostic>, Task<Document?>> fixFile) : FixAllProvider
{
    /// <summary>For providers that register only <see cref="TextEditAction" />.</summary>
    public static readonly FileFixAllProvider TextEdits = new(ApplyTextEditsAsync);

    private static readonly ImmutableArray<FixAllScope> Scopes =
        WellKnownFixAllProviders.BatchFixer.GetSupportedFixAllScopes().ToImmutableArray();

    // Edits that overlap compare as equal.
    private static readonly Comparer<TextChange> OverlapComparer = Comparer<TextChange>.Create((x, y) =>
        x.Span.OverlapsWith(y.Span) ? 0 : x.Span.CompareTo(y.Span));

    public override IEnumerable<FixAllScope> GetSupportedFixAllScopes() => Scopes;

    public override async Task<CodeAction?> GetFixAsync(FixAllContext fixAllContext)
    {
        var changed = false;
        var action = await Create(async (context, document, diagnostics) =>
        {
            var updated = await fixFile(context, document, diagnostics).ConfigureAwait(false);
            if (updated is not null)
            {
                changed = true;
            }

            return updated;
        }, Scopes).GetFixAsync(fixAllContext).ConfigureAwait(false);

        // Without this, a Fix All that has nothing to fix would offer an action that does nothing.
        return changed ? action : null;
    }

    private static async Task<Document?> ApplyTextEditsAsync(
        FixAllContext context,
        Document document,
        ImmutableArray<Diagnostic> diagnostics)
    {
        var accepted = new List<TextChange>();
        foreach (var diagnostic in diagnostics.OrderBy(d => d.Location.SourceSpan.Start))
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            TextEditAction? fix = null;
            await context.CodeFixProvider.RegisterCodeFixesAsync(new CodeFixContext(
                document,
                diagnostic,
                (action, _) =>
                {
                    if (action.EquivalenceKey == context.CodeActionEquivalenceKey)
                    {
                        fix = (TextEditAction)action;
                    }
                },
                context.CancellationToken)).ConfigureAwait(false);

            // The first fix wins a conflict, and the other one is dropped with all its edits.
            if (fix is null || Array.Exists(fix.Edits, edit =>
                    accepted.BinarySearch(edit, OverlapComparer) is >= 0 and var i && accepted[i] != edit))
            {
                continue;
            }

            foreach (var edit in fix.Edits)
            {
                var index = accepted.BinarySearch(edit, OverlapComparer);
                if (index < 0)
                {
                    accepted.Insert(~index, edit);
                }
            }
        }

        if (accepted.Count == 0)
        {
            return null;
        }

        var text = await document.GetTextAsync(context.CancellationToken).ConfigureAwait(false);
        return document.WithText(text.WithChanges(accepted));
    }
}
