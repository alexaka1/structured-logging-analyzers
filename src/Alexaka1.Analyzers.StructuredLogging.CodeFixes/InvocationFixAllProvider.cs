using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.Text;

using Alexaka1.Analyzers.StructuredLogging.Recognition;

namespace Alexaka1.Analyzers.StructuredLogging.CodeFixes;

/// <summary>
/// Fixes all calls of a document together. <see cref="WellKnownFixAllProviders.BatchFixer"/> would parse and bind
/// the whole file again for each of them.
/// </summary>
internal sealed class InvocationFixAllProvider(InvocationFixAllProvider.FindRewrite findRewrite)
    : DocumentBasedFixAllProvider(ImmutableArray.Create(
        FixAllScope.Document,
        FixAllScope.Project,
        FixAllScope.Solution,
        FixAllScope.ContainingMember,
        FixAllScope.ContainingType))
{
    public delegate InvocationRewrite? FindRewrite(
        Document document,
        SemanticModel model,
        KnownSymbols known,
        LoggingInvocationClassifier classifier,
        Diagnostic diagnostic,
        string? equivalenceKey,
        CancellationToken cancellationToken);

    protected override async Task<Document?> FixAllAsync(
        FixAllContext fixAllContext,
        Document document,
        ImmutableArray<Diagnostic> diagnostics)
    {
        var cancellationToken = fixAllContext.CancellationToken;
        var model = await document.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false);
        if (model is null)
        {
            return null;
        }

        var known = KnownSymbols.Resolve(model.Compilation, cancellationToken);
        var classifier = new LoggingInvocationClassifier(known);
        var rewrites = new List<InvocationRewrite>();
        foreach (var diagnostic in diagnostics.OrderBy(diagnostic => diagnostic.Location.SourceSpan.Start))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (findRewrite(document, model, known, classifier, diagnostic, fixAllContext.CodeActionEquivalenceKey,
                    cancellationToken) is { } rewrite)
            {
                rewrites.Add(rewrite);
            }
        }

        var changes = GetChanges(model, rewrites, cancellationToken);
        var merged = new List<TextChange>();
        foreach (var rewrite in rewrites)
        {
            // A logging call can contain another one. The first diagnostic wins when both change the same text.
            if (changes.TryGetValue(rewrite, out var added) &&
                !merged.Exists(change => Array.Exists(added, other => Conflicts(change.Span, other.Span))))
            {
                merged.AddRange(added);
            }
        }

        if (merged.Count == 0)
        {
            return null;
        }

        var text = await document.GetTextAsync(cancellationToken).ConfigureAwait(false);
        return document.WithText(text.WithChanges(merged.OrderBy(change => change.Span.Start)));
    }

    private static Dictionary<InvocationRewrite, TextChange[]> GetChanges(
        SemanticModel model,
        List<InvocationRewrite> rewrites,
        CancellationToken cancellationToken)
    {
        var changes = new Dictionary<InvocationRewrite, TextChange[]>();
        var pending = rewrites.OrderBy(rewrite => rewrite.Original.FullSpan.Start).ToList();
        var settled = new HashSet<InvocationRewrite>();

        // One rewrite can hide or cause an error that decides about another one in the same member. Without
        // errors there is nothing to mix up, so only the other members need the rounds below.
        var batch = SelectDisjoint(pending, rewrite => rewrite.Original.FullSpan);
        var bound = RewrittenInvocation.BindAll(model, batch, cancellationToken);
        foreach (var member in batch.GroupBy(rewrite => rewrite.IndependentSpan))
        {
            if (member.All(rewrite => bound.TryGetValue(rewrite, out var result) && !result.HasErrors))
            {
                Settle(member);
            }
        }

        // One rewrite per member gives each the same answer as on its own.
        while (pending.RemoveAll(settled.Contains) >= 0 && pending.Count > 0)
        {
            batch = SelectDisjoint(pending, rewrite => rewrite.IndependentSpan);
            bound = RewrittenInvocation.BindAll(model, batch, cancellationToken);
            Settle(batch);
        }

        return changes;

        void Settle(IEnumerable<InvocationRewrite> decided)
        {
            foreach (var rewrite in decided)
            {
                settled.Add(rewrite);
                if (bound.TryGetValue(rewrite, out var result) &&
                    rewrite.GetChanges(result, cancellationToken) is { } accepted)
                {
                    changes.Add(rewrite, accepted);
                }
            }
        }
    }

    private static List<InvocationRewrite> SelectDisjoint(
        List<InvocationRewrite> rewrites,
        Func<InvocationRewrite, TextSpan> getSpan)
    {
        var selected = new List<InvocationRewrite>();
        var end = 0;
        foreach (var rewrite in rewrites)
        {
            var span = getSpan(rewrite);
            if (selected.Count == 0 || span.Start >= end)
            {
                selected.Add(rewrite);
                end = span.End;
            }
        }

        return selected;
    }

    private static bool Conflicts(TextSpan first, TextSpan second) =>
        first.Start == second.Start || (first.Start < second.End && second.Start < first.End);
}
