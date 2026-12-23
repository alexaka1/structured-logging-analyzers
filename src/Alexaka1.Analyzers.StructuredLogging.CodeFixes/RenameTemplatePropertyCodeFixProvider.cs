using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.Text;

using Alexaka1.Analyzers.StructuredLogging.Mapping;
using Alexaka1.Analyzers.StructuredLogging.Parsing;

namespace Alexaka1.Analyzers.StructuredLogging.CodeFixes;

[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(RenameTemplatePropertyCodeFixProvider))]
[Shared]
public sealed class RenameTemplatePropertyCodeFixProvider : CodeFixProvider
{
    internal const string LeafEquivalenceKey = nameof(RenameTemplatePropertyCodeFixProvider) + ".Leaf";
    internal const string QualifiedEquivalenceKey = nameof(RenameTemplatePropertyCodeFixProvider) + ".Qualified";

    public override ImmutableArray<string> FixableDiagnosticIds =>
        ImmutableArray.Create(
            DiagnosticIds.InconsistentTemplatePropertyNaming,
            DiagnosticIds.PositionalPropertyUsed,
            DiagnosticIds.DuplicateTemplateProperty);

    public override FixAllProvider GetFixAllProvider() => WellKnownFixAllProviders.BatchFixer;

    public override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        foreach (var diagnostic in context.Diagnostics)
        {
            if (diagnostic.Properties.TryGetValue(FixProperties.AllowRewrite, out var allow) &&
                string.Equals(allow, "false", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (diagnostic.Properties.TryGetValue(FixProperties.TemplateNames, out var templateNames))
            {
                var changes = await ResolveTemplateRenameAsync(
                    context.Document, diagnostic, templateNames!, context.CancellationToken).ConfigureAwait(false);
                if (changes is not null)
                {
                    context.RegisterCodeFix(
                        CodeAction.Create(
                            $"Rename properties to '{templateNames!.Replace("|", "', '")}'",
                            async ct => context.Document.WithText(
                                (await context.Document.GetTextAsync(ct).ConfigureAwait(false)).WithChanges(changes)),
                            LeafEquivalenceKey),
                        diagnostic);
                }

                continue;
            }

            if (!diagnostic.Properties.TryGetValue(FixProperties.SuggestedName, out var suggested) ||
                string.IsNullOrEmpty(suggested) ||
                await ResolveNameSpanAsync(context.Document, diagnostic, context.CancellationToken)
                    .ConfigureAwait(false) is null)
            {
                continue;
            }

            context.RegisterCodeFix(
                CodeAction.Create(
                    $"Rename property to '{suggested}'",
                    ct => ApplyAsync(context.Document, diagnostic, suggested!, ct),
                    LeafEquivalenceKey),
                diagnostic);

            if (diagnostic.Properties.TryGetValue(FixProperties.QualifiedSuggestedName, out var qualified) &&
                !string.IsNullOrEmpty(qualified) &&
                !string.Equals(qualified, suggested, StringComparison.Ordinal))
            {
                context.RegisterCodeFix(
                    CodeAction.Create(
                        $"Rename property to '{qualified}'",
                        ct => ApplyAsync(context.Document, diagnostic, qualified!, ct),
                        QualifiedEquivalenceKey),
                    diagnostic);
            }
        }
    }

    private static async Task<Document> ApplyAsync(
        Document document,
        Diagnostic diagnostic,
        string suggested,
        CancellationToken cancellationToken)
    {
        var span = await ResolveNameSpanAsync(document, diagnostic, cancellationToken).ConfigureAwait(false);
        if (span is null)
        {
            return document;
        }

        var text = await document.GetTextAsync(cancellationToken).ConfigureAwait(false);
        return document.WithText(text.WithChanges(new TextChange(span.Value, suggested)));
    }

    private static async Task<TextSpan?> ResolveNameSpanAsync(
        Document document,
        Diagnostic diagnostic,
        CancellationToken cancellationToken)
    {
        if (!diagnostic.Properties.TryGetValue(FixProperties.NameLogicalStart, out var startText) ||
            !diagnostic.Properties.TryGetValue(FixProperties.NameLogicalLength, out var lengthText) ||
            !int.TryParse(startText, out var logicalStart) ||
            !int.TryParse(lengthText, out var logicalLength))
        {
            return null;
        }

        var map = await AddDestructuringCodeFixProvider
            .TryMapContainingTemplateAsync(document, diagnostic.Location.SourceSpan, cancellationToken)
            .ConfigureAwait(false);
        var root = await document.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false);
        return map is null || root is null ? null : GetNameSpan(root, map, logicalStart, logicalLength);
    }

    private static async Task<TextChange[]?> ResolveTemplateRenameAsync(
        Document document,
        Diagnostic diagnostic,
        string templateNames,
        CancellationToken cancellationToken)
    {
        var map = await AddDestructuringCodeFixProvider
            .TryMapContainingTemplateAsync(document, diagnostic.Location.SourceSpan, cancellationToken)
            .ConfigureAwait(false);
        var root = await document.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false);
        if (map is null || root is null)
        {
            return null;
        }

        var names = templateNames.Split('|');
        var holes = MessageTemplateParser.Parse(map.Value, TemplateDialect.MicrosoftOrNLog).Properties;
        var changes = new TextChange[names.Length];
        for (var i = 0; i < names.Length; i++)
        {
            if (GetNameSpan(root, map, holes[i].NameStartIndex, holes[i].NameLength) is not { } span)
            {
                return null;
            }

            changes[i] = new TextChange(span, names[i]);
        }

        return changes;
    }

    // A name split across literals (`"{user" + "Id}"`) would take the code between them with it.
    private static TextSpan? GetNameSpan(SyntaxNode root, TemplateSourceMap map, int logicalStart, int logicalLength) =>
        map.TryGetSpan(logicalStart, logicalLength) is { } span && root.FindToken(span.Start).Span.Contains(span)
            ? span
            : null;
}
