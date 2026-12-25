using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

using Alexaka1.Analyzers.StructuredLogging.Mapping;

namespace Alexaka1.Analyzers.StructuredLogging.CodeFixes;

[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(AddDestructuringCodeFixProvider))]
[Shared]
public sealed class AddDestructuringCodeFixProvider : CodeFixProvider
{
    public override ImmutableArray<string> FixableDiagnosticIds => ImmutableArray.Create(
        DiagnosticIds.AnonymousObjectMustBeDestructured,
        DiagnosticIds.ComplexObjectShouldBeDestructured);

    public override FixAllProvider GetFixAllProvider() => FileFixAllProvider.TextEdits;

    public override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        foreach (var diagnostic in context.Diagnostics)
        {
            if (await ResolveInsertPositionAsync(context.Document, diagnostic, context.CancellationToken)
                    .ConfigureAwait(false) is not { } insertAt)
            {
                continue;
            }

            context.RegisterCodeFix(
                new TextEditAction(
                    "Add destructuring to property",
                    nameof(AddDestructuringCodeFixProvider),
                    context.Document,
                    new TextChange(new TextSpan(insertAt, 0), "@")),
                diagnostic);
        }
    }

    private static async Task<int?> ResolveInsertPositionAsync(Document document, Diagnostic diagnostic,
        CancellationToken cancellationToken)
    {
        if (diagnostic.Properties.TryGetValue(FixProperties.InsertLogicalIndex, out var logicalText) &&
            int.TryParse(logicalText, out var logicalIndex))
        {
            var mapped =
                await TryMapContainingTemplateAsync(document, diagnostic.Location.SourceSpan, cancellationToken)
                    .ConfigureAwait(false);
            if (mapped is null)
            {
                return null;
            }

            return mapped.TryGetSourceStart(logicalIndex);
        }

        return null;
    }

    internal static async Task<TemplateSourceMap?> TryMapContainingTemplateAsync(
        Document document,
        TextSpan span,
        CancellationToken cancellationToken)
    {
        var root = await document.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false);
        var model = await document.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false);
        if (root is null || model is null)
        {
            return null;
        }

        var token = root.FindToken(span.Start);
        var attributeArgument = token.Parent?.FirstAncestorOrSelf<AttributeArgumentSyntax>();
        var argument = token.Parent?.FirstAncestorOrSelf<ArgumentSyntax>();
        var expression = attributeArgument?.Expression ??
                         argument?.Expression ??
                         // Logical offsets are relative to the whole initializer of a constant template.
                         token.Parent?.FirstAncestorOrSelf<EqualsValueClauseSyntax>()?.Value;
        if (expression is null)
        {
            return null;
        }

        return LiteralSpanMapper.TryMap(model, expression, cancellationToken, out var map) ? map : null;
    }
}
