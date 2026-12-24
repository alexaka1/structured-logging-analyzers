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

    private static readonly InvocationFixAllProvider FixAll = new(FindRewrite);

    public override ImmutableArray<string> FixableDiagnosticIds =>
        ImmutableArray.Create(DiagnosticIds.TemplateIsNotCompileTimeConstant);

    public override FixAllProvider GetFixAllProvider() => FixAll;

    public override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        var model = await context.Document.GetSemanticModelAsync(context.CancellationToken)
            .ConfigureAwait(false);
        if (model is null)
        {
            return;
        }

        var known = KnownSymbols.Resolve(model.Compilation, context.CancellationToken);
        var classifier = new LoggingInvocationClassifier(known);
        foreach (var diagnostic in context.Diagnostics)
        {
            if (Find(LeafEquivalenceKey) is not { } leaf ||
                RewrittenInvocation.Bind(model, leaf, context.CancellationToken) is not { } bound ||
                leaf.GetChanges(bound, context.CancellationToken) is not { } leafChanges)
            {
                continue;
            }

            Register("Convert to compile-time constant message template", leafChanges, LeafEquivalenceKey);

            // Both actions insert the same values, so the qualified one does not have to bind again.
            if (Find(QualifiedEquivalenceKey)?.GetChanges(bound, context.CancellationToken) is { } qualifiedChanges)
            {
                Register(
                    "Convert to compile-time constant message template using qualified names",
                    qualifiedChanges,
                    QualifiedEquivalenceKey);
            }

            InvocationRewrite? Find(string equivalenceKey) =>
                FindRewrite(context.Document, model, known, classifier, diagnostic, equivalenceKey,
                    context.CancellationToken);

            void Register(string title, TextChange[] changes, string equivalenceKey) =>
                context.RegisterCodeFix(
                    CodeAction.Create(
                        title,
                        async ct =>
                        {
                            var text = await context.Document.GetTextAsync(ct).ConfigureAwait(false);
                            return context.Document.WithText(text.WithChanges(changes));
                        },
                        equivalenceKey),
                    diagnostic);
        }
    }

    private static InvocationRewrite? FindRewrite(
        Document document,
        SemanticModel model,
        KnownSymbols known,
        LoggingInvocationClassifier classifier,
        Diagnostic diagnostic,
        string? equivalenceKey,
        CancellationToken cancellationToken)
    {
        if (equivalenceKey is not (LeafEquivalenceKey or QualifiedEquivalenceKey) ||
            model.SyntaxTree.GetRoot(cancellationToken)
                    .FindNode(diagnostic.Location.SourceSpan, getInnermostNodeForTie: true)
                is not InterpolatedStringExpressionSyntax interpolated ||
            !HasInterpolation(interpolated))
        {
            return null;
        }

        var style = AnalyzerSettings.From(
            document.Project.AnalyzerOptions.AnalyzerConfigOptionsProvider,
            interpolated.SyntaxTree).GetNaming(DiagnosticIds.InconsistentTemplatePropertyNaming);
        if (!TryBuild(interpolated, model, style, ExpressionPropertyName.Kind.Leaf,
                out var leafTemplate, out var values, cancellationToken))
        {
            return null;
        }

        var template = leafTemplate;
        if (equivalenceKey == QualifiedEquivalenceKey &&
            (!TryBuild(interpolated, model, style, ExpressionPropertyName.Kind.Qualified,
                 out template, out _, cancellationToken) ||
             template == leafTemplate))
        {
            return null;
        }

        var argument = interpolated.FirstAncestorOrSelf<ArgumentSyntax>();
        var invocation = argument?.FirstAncestorOrSelf<InvocationExpressionSyntax>();
        if (argument is null || invocation is null || invocation.ArgumentList.ContainsDiagnostics)
        {
            return null;
        }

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

        var valueArguments = values.ConvertAll(SyntaxFactory.Argument);
        valueArguments[valueArguments.Count - 1] =
            valueArguments[valueArguments.Count - 1].WithTrailingTrivia(argument.GetTrailingTrivia());
        var rewritten = invocation.WithArgumentList(invocation.ArgumentList.WithArguments(
            arguments
                .Replace(argument, argument.WithExpression(TemplateLiteral(leafTemplate)))
                .InsertRange(templateIndex + 1, valueArguments)));

        // Replacing the syntax node can produce a text change far larger than the call, and Fix All drops
        // the changes that overlap it.
        var replacement = string.Join(", ", values.Prepend<SyntaxNode>(TemplateLiteral(template)));
        return new InvocationRewrite(invocation, rewritten, (bound, ct) =>
            KeepsTemplate(bound, leafTemplate, ct)
                ? [new TextChange(argument.Expression.Span, replacement)]
                : null);
    }

    private static LiteralExpressionSyntax TemplateLiteral(string template) =>
        SyntaxFactory.LiteralExpression(SyntaxKind.StringLiteralExpression, SyntaxFactory.Literal(template));

    private static bool KeepsTemplate(RewrittenInvocation bound, string template, CancellationToken cancellationToken)
    {
        // NLog's obsolete `Error(string message, Exception exception)` leaves the hole empty.
        if (IsException(bound.Method.OriginalDefinition.Parameters.Last().Type) ||
            bound.ReplacesParamsArray(cancellationToken))
        {
            return false;
        }

        // The rewritten call can select an unrelated overload that does not take a template.
        return bound.Classifier.GetTemplateParameterName(bound.Method) is { } templateParameter &&
               TemplateArgumentResolver.FindTemplate(
                       bound.Model, bound.Syntax, bound.Method, templateParameter, cancellationToken)
                   ?.Expression is LiteralExpressionSyntax { Token.ValueText: var boundTemplate } &&
               boundTemplate == template &&
               // The first value would become the `eventId` of `Audit(string template, int eventId, params object[] values)`.
               bound.Method.Parameters
                   .SkipWhile(parameter => parameter.Name != templateParameter)
                   .Skip(1)
                   .All(PropertyArgumentMapper.IsTemplateValue);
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
