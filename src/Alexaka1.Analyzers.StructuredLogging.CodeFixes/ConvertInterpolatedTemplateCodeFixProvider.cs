using System.Globalization;
using System.Text;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

using Alexaka1.Analyzers.StructuredLogging.Classification;
using Alexaka1.Analyzers.StructuredLogging.Configuration;
using Alexaka1.Analyzers.StructuredLogging.Mapping;
using Alexaka1.Analyzers.StructuredLogging.Recognition;

namespace Alexaka1.Analyzers.StructuredLogging.CodeFixes;

[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(ConvertInterpolatedTemplateCodeFixProvider))]
[Shared]
public sealed class ConvertInterpolatedTemplateCodeFixProvider : CodeFixProvider
{
    internal const string LeafEquivalenceKey = nameof(ConvertInterpolatedTemplateCodeFixProvider) + ".Leaf";
    internal const string QualifiedEquivalenceKey = nameof(ConvertInterpolatedTemplateCodeFixProvider) + ".Qualified";

    private static readonly FixAllProvider FixAll = FixAllProvider.Create(
        FixAllAsync, WellKnownFixAllProviders.BatchFixer.GetSupportedFixAllScopes().ToImmutableArray());

    public override ImmutableArray<string> FixableDiagnosticIds =>
        ImmutableArray.Create(DiagnosticIds.TemplateIsNotCompileTimeConstant);

    public override FixAllProvider GetFixAllProvider() => FixAll;

    public override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        var root = await context.Document.GetSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);
        if (root is null)
        {
            return;
        }

        var model = await context.Document.GetSemanticModelAsync(context.CancellationToken)
            .ConfigureAwait(false);
        if (model is null)
        {
            return;
        }

        var classifier = new LoggingInvocationClassifier(
            KnownSymbols.Resolve(model.Compilation, context.CancellationToken));
        foreach (var diagnostic in context.Diagnostics)
        {
            var node = root.FindNode(diagnostic.Location.SourceSpan, getInnermostNodeForTie: true);
            var interpolated = node as InterpolatedStringExpressionSyntax;
            if (interpolated is null || !HasInterpolation(interpolated))
            {
                continue;
            }

            var style = AnalyzerSettings.From(
                context.Document.Project.AnalyzerOptions.AnalyzerConfigOptionsProvider,
                interpolated.SyntaxTree).GetNaming(DiagnosticIds.InconsistentTemplatePropertyNaming);

            if (!TryBuild(interpolated, model, style, ExpressionPropertyName.Kind.Leaf,
                    out var leafTemplate, out var values, context.CancellationToken) ||
                GetRewrite(interpolated, model, classifier, leafTemplate, values, context.CancellationToken)
                    is not { } rewrite ||
                RewrittenInvocation.FindSafe(model, [rewrite], context.CancellationToken).Count == 0)
            {
                continue;
            }

            context.RegisterCodeFix(
                CodeAction.Create(
                    "Convert to compile-time constant message template",
                    ct => ApplyAsync(context.Document, diagnostic, ExpressionPropertyName.Kind.Leaf, ct),
                    LeafEquivalenceKey),
                diagnostic);

            if (TryBuild(interpolated, model, style, ExpressionPropertyName.Kind.Qualified,
                    out var qualifiedTemplate, out _, context.CancellationToken) &&
                !string.Equals(qualifiedTemplate, leafTemplate, StringComparison.Ordinal))
            {
                context.RegisterCodeFix(
                    CodeAction.Create(
                        "Convert to compile-time constant message template using qualified names",
                        ct => ApplyAsync(context.Document, diagnostic, ExpressionPropertyName.Kind.Qualified, ct),
                        QualifiedEquivalenceKey),
                    diagnostic);
            }
        }
    }

    private static async Task<Document?> FixAllAsync(
        FixAllContext context,
        Document document,
        ImmutableArray<Diagnostic> diagnostics)
    {
        var root = await document.GetSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);
        var model = await document.GetSemanticModelAsync(context.CancellationToken).ConfigureAwait(false);
        if (root is null || model is null)
        {
            return document;
        }

        var classifier = new LoggingInvocationClassifier(
            KnownSymbols.Resolve(model.Compilation, context.CancellationToken));
        var style = AnalyzerSettings.From(
            document.Project.AnalyzerOptions.AnalyzerConfigOptionsProvider,
            root.SyntaxTree).GetNaming(DiagnosticIds.InconsistentTemplatePropertyNaming);
        var fixes = new List<(InvocationRewrite Rewrite, TextChange Change)>();
        foreach (var diagnostic in diagnostics.OrderBy(diagnostic => diagnostic.Location.SourceSpan.Start))
        {
            if (root.FindNode(diagnostic.Location.SourceSpan, getInnermostNodeForTie: true)
                    is not InterpolatedStringExpressionSyntax interpolated ||
                !HasInterpolation(interpolated) ||
                !TryBuild(interpolated, model, style, ExpressionPropertyName.Kind.Leaf,
                    out var leafTemplate, out var values, context.CancellationToken) ||
                GetRewrite(interpolated, model, classifier, leafTemplate, values, context.CancellationToken)
                    is not { } rewrite)
            {
                continue;
            }

            var template = leafTemplate;
            if (context.CodeActionEquivalenceKey == QualifiedEquivalenceKey &&
                (!TryBuild(interpolated, model, style, ExpressionPropertyName.Kind.Qualified,
                     out template, out values, context.CancellationToken) ||
                 template == leafTemplate))
            {
                continue;
            }

            fixes.Add((rewrite, GetChange(interpolated, template, values)));
        }

        var safe = RewrittenInvocation.FindSafe(
            model, fixes.ConvertAll(fix => fix.Rewrite), context.CancellationToken);
        var changes = new List<TextChange>();
        foreach (var (rewrite, change) in fixes)
        {
            // A template can contain another logging call, which then keeps its diagnostic.
            if (safe.Contains(rewrite) &&
                (changes.Count == 0 || changes[changes.Count - 1].Span.End <= change.Span.Start))
            {
                changes.Add(change);
            }
        }

        var text = await document.GetTextAsync(context.CancellationToken).ConfigureAwait(false);
        return document.WithText(text.WithChanges(changes));
    }

    private static async Task<Document> ApplyAsync(
        Document document,
        Diagnostic diagnostic,
        ExpressionPropertyName.Kind nameKind,
        CancellationToken cancellationToken)
    {
        var root = await document.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false);
        if (root is null)
        {
            return document;
        }

        var model = await document.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false);
        if (model is null)
        {
            return document;
        }

        var node = root.FindNode(diagnostic.Location.SourceSpan, getInnermostNodeForTie: true);
        if (node is not InterpolatedStringExpressionSyntax interpolated)
        {
            return document;
        }

        var style = AnalyzerSettings.From(
            document.Project.AnalyzerOptions.AnalyzerConfigOptionsProvider,
            interpolated.SyntaxTree).GetNaming(DiagnosticIds.InconsistentTemplatePropertyNaming);

        if (!TryBuild(interpolated, model, style, nameKind, out var template, out var values, cancellationToken))
        {
            return document;
        }

        var text = await document.GetTextAsync(cancellationToken).ConfigureAwait(false);
        return document.WithText(text.WithChanges(GetChange(interpolated, template, values)));
    }

    private static TextChange GetChange(
        InterpolatedStringExpressionSyntax interpolated,
        string template,
        List<ExpressionSyntax> values) =>
        new(interpolated.FirstAncestorOrSelf<ArgumentSyntax>()!.Expression.Span,
            string.Join(", ", values.Prepend<SyntaxNode>(TemplateLiteral(template))));

    private static LiteralExpressionSyntax TemplateLiteral(string template) =>
        SyntaxFactory.LiteralExpression(SyntaxKind.StringLiteralExpression, SyntaxFactory.Literal(template));

    private static InvocationRewrite? GetRewrite(
        InterpolatedStringExpressionSyntax interpolated,
        SemanticModel model,
        LoggingInvocationClassifier classifier,
        string template,
        List<ExpressionSyntax> valueExpressions,
        CancellationToken cancellationToken)
    {
        var argument = interpolated.FirstAncestorOrSelf<ArgumentSyntax>();
        var invocation = argument?.FirstAncestorOrSelf<InvocationExpressionSyntax>();
        if (argument is null || invocation is null || invocation.ArgumentList.ContainsDiagnostics)
        {
            return null;
        }

        var newTemplateArgument = argument.WithExpression(TemplateLiteral(template));

        var method = LoggingInvocationClassifier.ResolveMethod(model, invocation, cancellationToken);
        if (method is null ||
            // ZLogger 1.x throws on named holes.
            classifier.IsZLogger(method) ||
            // `$"{{Name}} {id}", name` has a real {Name} hole at runtime that already owns the argument.
            (HasLiteralBrace(interpolated) &&
             HasTemplateValues(model, invocation, method, argument, cancellationToken)))
        {
            return null;
        }

        var arguments = invocation.ArgumentList.Arguments;
        var templateIndex = arguments.IndexOf(argument);
        if (templateIndex < 0)
        {
            return null;
        }

        var values = valueExpressions.ConvertAll(SyntaxFactory.Argument);
        values[values.Count - 1] = values[values.Count - 1].WithTrailingTrivia(argument.GetTrailingTrivia());
        var updatedInvocation = invocation.WithArgumentList(invocation.ArgumentList.WithArguments(
            arguments
                .Replace(argument, newTemplateArgument)
                .InsertRange(templateIndex + 1, values)));
        return new InvocationRewrite(invocation, updatedInvocation, (bound, ct) => IsSafe(bound, template, ct));
    }

    private static bool IsSafe(RewrittenInvocation bound, string template, CancellationToken cancellationToken)
    {
        // NLog's obsolete `Error(string message, Exception exception)` leaves the hole empty.
        if (IsException(bound.Method.OriginalDefinition.Parameters.Last().Type) ||
            bound.ReplacesParamsArray(cancellationToken))
        {
            return false;
        }

        // The rewritten call can select an unrelated overload that does not take a template.
        var boundClassifier = new LoggingInvocationClassifier(bound.Known);
        if (boundClassifier.GetTemplateParameterName(bound.Method) is not { } templateParameter ||
            TemplateArgumentResolver.FindTemplate(
                    bound.Model, bound.Syntax, bound.Method, templateParameter, cancellationToken)
                ?.Expression is not LiteralExpressionSyntax { Token.ValueText: var boundTemplate } ||
            boundTemplate != template ||
            // The first value would become the `eventId` of `Audit(string template, int eventId, params object[] values)`.
            bound.Method.Parameters
                .SkipWhile(parameter => parameter.Name != templateParameter)
                .Skip(1)
                .Any(parameter => !PropertyArgumentMapper.IsTemplateValue(parameter)))
        {
            return false;
        }

        return true;
    }

    private static bool IsException(ITypeSymbol type) => type is
    {
        Name: "Exception",
        ContainingNamespace: { Name: "System", ContainingNamespace.IsGlobalNamespace: true }
    };

    private static bool HasOuterComment(InterpolationSyntax interpolation)
    {
        foreach (var trivia in interpolation.DescendantTrivia())
        {
            if ((trivia.IsKind(SyntaxKind.MultiLineCommentTrivia) ||
                 trivia.IsKind(SyntaxKind.SingleLineCommentTrivia)) &&
                !interpolation.Expression.Span.Contains(trivia.Span))
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasLiteralBrace(InterpolatedStringExpressionSyntax interpolated)
    {
        foreach (var content in interpolated.Contents)
        {
            if (content is InterpolatedStringTextSyntax text && text.TextToken.ValueText.IndexOf('{') >= 0)
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasTemplateValues(
        SemanticModel model,
        InvocationExpressionSyntax invocation,
        IMethodSymbol method,
        ArgumentSyntax template,
        CancellationToken cancellationToken)
    {
        var arguments = TemplateArgumentResolver.MapArguments(model, invocation, method, cancellationToken);
        var templateOrdinal = arguments.Find(argument => argument.Argument == template)?.Ordinal ?? 0;
        return arguments.Exists(argument => argument.Ordinal > templateOrdinal);
    }

    private static bool HasInterpolation(InterpolatedStringExpressionSyntax interpolated)
    {
        foreach (var content in interpolated.Contents)
        {
            if (content is InterpolationSyntax)
            {
                return true;
            }
        }

        return false;
    }

    private static bool TryBuild(
        InterpolatedStringExpressionSyntax interpolated,
        SemanticModel model,
        PropertyNamingStyle style,
        ExpressionPropertyName.Kind nameKind,
        out string template,
        out List<ExpressionSyntax> values,
        CancellationToken cancellationToken)
    {
        var builder = new StringBuilder();
        values = new List<ExpressionSyntax>();
        var used = new HashSet<string>(StringComparer.Ordinal);
        template = string.Empty;

        foreach (var content in interpolated.Contents)
        {
            switch (content)
            {
                case InterpolatedStringTextSyntax text:
                    if (LiteralSpanMapper.InterpolatedTextUsesDoubleBraceEscapes(interpolated))
                    {
                        builder.Append(text.TextToken.ValueText);
                    }
                    else
                    {
                        AppendEscapedTemplateText(builder, text.TextToken.ValueText);
                    }

                    break;
                case InterpolationSyntax interpolation:
                    var type = model.GetTypeInfo(interpolation.Expression, cancellationToken).Type;
                    var alignment = interpolation.AlignmentClause is { } clause
                        ? model.GetConstantValue(clause.Value, cancellationToken).Value as int?
                        : null;
                    if (HasOuterComment(interpolation) ||
                        (interpolation.AlignmentClause is not null && alignment is null) ||
                        type is { IsRefLikeType: true } ||
                        type?.TypeKind is TypeKind.Pointer or TypeKind.FunctionPointer)
                    {
                        return false;
                    }

                    var name = ExpressionPropertyName.Uniquify(
                        ExpressionPropertyName.TrySuggest(interpolation.Expression, style, nameKind)
                        ?? PropertyNaming.Suggest("Value", style),
                        used);
                    if (name is null)
                    {
                        return false;
                    }

                    builder.Append('{');
                    builder.Append(name);
                    if (interpolation.AlignmentClause != null)
                    {
                        builder.Append(',');
                        builder.Append(alignment!.Value.ToString(CultureInfo.InvariantCulture));
                    }

                    if (interpolation.FormatClause != null)
                    {
                        builder.Append(':');
                        builder.Append(interpolation.FormatClause.FormatStringToken.ValueText);
                    }

                    builder.Append('}');
                    values.Add(interpolation.Expression.WithoutTrivia());
                    break;
                default:
                    return false;
            }
        }

        template = builder.ToString();
        return true;
    }

    private static void AppendEscapedTemplateText(StringBuilder builder, string text)
    {
        foreach (var character in text)
        {
            if (character is '{' or '}')
            {
                builder.Append(character);
            }

            builder.Append(character);
        }
    }
}
