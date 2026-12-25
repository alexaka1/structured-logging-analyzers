using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.Text;

namespace Alexaka1.Analyzers.StructuredLogging.CodeFixes;

/// <summary>A fix whose edits <see cref="FileFixAllProvider.TextEdits" /> can combine with others.</summary>
internal sealed class TextEditAction(
    string title,
    string equivalenceKey,
    Document document,
    params TextChange[] edits) : CodeAction
{
    public override string Title => title;
    public override string EquivalenceKey => equivalenceKey;
    public TextChange[] Edits => edits;

    protected override async Task<Document> GetChangedDocumentAsync(CancellationToken cancellationToken)
    {
        var text = await document.GetTextAsync(cancellationToken).ConfigureAwait(false);
        return document.WithText(text.WithChanges(edits));
    }
}
