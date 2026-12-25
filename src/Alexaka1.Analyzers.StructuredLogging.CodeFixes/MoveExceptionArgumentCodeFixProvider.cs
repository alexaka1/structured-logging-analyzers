using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

using Alexaka1.Analyzers.StructuredLogging.Mapping;
using Alexaka1.Analyzers.StructuredLogging.Parsing;
using Alexaka1.Analyzers.StructuredLogging.Recognition;

namespace Alexaka1.Analyzers.StructuredLogging.CodeFixes;

[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(MoveExceptionArgumentCodeFixProvider))]
[Shared]
public sealed class MoveExceptionArgumentCodeFixProvider : CodeFixProvider
{
    private const string InvocationAnnotation = "AASL0005.invocation";

    private static readonly FixAllProvider FixAll = FixAllProvider.Create(
        FixAllAsync, WellKnownFixAllProviders.BatchFixer.GetSupportedFixAllScopes().ToImmutableArray());

    public override ImmutableArray<string> FixableDiagnosticIds =>
        ImmutableArray.Create(DiagnosticIds.ExceptionPassedAsTemplateArgument);

    public override FixAllProvider GetFixAllProvider() => FixAll;

    public override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        var root = await context.Document.GetSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);
        var model = await context.Document.GetSemanticModelAsync(context.CancellationToken).ConfigureAwait(false);
        if (root is null || model is null)
        {
            return;
        }

        var known = KnownSymbols.Resolve(model.Compilation, context.CancellationToken);
        var classifier = new LoggingInvocationClassifier(known);
        foreach (var diagnostic in context.Diagnostics)
        {
            if (GetFixCandidate(root, model, known, classifier, diagnostic, context.CancellationToken) is not { } fix ||
                RewrittenInvocation.FindSafe(model, [fix.Rewrite], context.CancellationToken).Count == 0)
            {
                continue;
            }

            context.RegisterCodeFix(
                CodeAction.Create(
                    "Pass exception to the exception argument",
                    ct => ApplyAsync(context.Document, root, [fix], ct),
                    nameof(MoveExceptionArgumentCodeFixProvider)),
                diagnostic);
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

        var known = KnownSymbols.Resolve(model.Compilation, context.CancellationToken);
        var classifier = new LoggingInvocationClassifier(known);
        var fixes = new List<FixCandidate>();
        foreach (var diagnostic in diagnostics.OrderBy(diagnostic => diagnostic.Location.SourceSpan.Start))
        {
            if (GetFixCandidate(root, model, known, classifier, diagnostic, context.CancellationToken) is { } fix)
            {
                fixes.Add(fix);
            }
        }

        var safe = RewrittenInvocation.FindSafe(
            model, fixes.ConvertAll(fix => fix.Rewrite), context.CancellationToken);
        // Only one exception of a call can move.
        var calls = new HashSet<SyntaxNode>();
        fixes.RemoveAll(fix => !safe.Contains(fix.Rewrite) || !calls.Add(fix.Rewrite.Original));

        // A call inside an exception that moves keeps its diagnostic.
        var moved = new HashSet<SyntaxNode>(fixes.ConvertAll(fix => fix.ExceptionArgument));
        fixes.RemoveAll(fix => fix.Rewrite.Original.Ancestors().Any(moved.Contains));
        return await ApplyAsync(document, root, fixes, context.CancellationToken).ConfigureAwait(false);
    }

    private static async Task<Document> ApplyAsync(
        Document document,
        SyntaxNode root,
        List<FixCandidate> fixes,
        CancellationToken cancellationToken)
    {
        var fixesByCall = fixes.ToDictionary<FixCandidate, SyntaxNode>(fix => fix.Rewrite.Original);
        var updatedRoot = root.ReplaceNodes(fixesByCall.Keys, (original, updated) =>
        {
            // In `updated`, another argument can contain a call that has already changed.
            var fix = fixesByCall[original];
            var oldArguments = fix.Rewrite.Original.ArgumentList.Arguments;
            var invocation = (InvocationExpressionSyntax)updated;
            var arguments = invocation.ArgumentList.Arguments;
            var moved = MoveException(
                invocation,
                arguments[oldArguments.IndexOf(fix.Template.Argument)],
                arguments[oldArguments.IndexOf(fix.ExceptionArgument)])!;
            return fix.HoleIndex is null ? moved : moved.WithAdditionalAnnotations(fix.Annotation);
        });
        var updatedDocument = document.WithSyntaxRoot(updatedRoot);
        if (fixes.TrueForAll(fix => fix.HoleIndex is null))
        {
            return updatedDocument;
        }

        return await RemoveHolesAsync(updatedDocument, fixes, cancellationToken).ConfigureAwait(false);
    }

    private static FixCandidate? GetFixCandidate(
        SyntaxNode root,
        SemanticModel model,
        KnownSymbols known,
        LoggingInvocationClassifier classifier,
        Diagnostic diagnostic,
        CancellationToken cancellationToken)
    {
        // The exception can itself be a call, so start from the argument that holds it.
        var exceptionArgument = root.FindNode(diagnostic.Location.SourceSpan, getInnermostNodeForTie: true)
            .FirstAncestorOrSelf<ArgumentSyntax>();
        if (exceptionArgument?.Parent?.Parent is not InvocationExpressionSyntax invocation)
        {
            return null;
        }

        var method = LoggingInvocationClassifier.ResolveMethod(model, invocation, cancellationToken);
        if (method is null)
        {
            return null;
        }

        var templateParameterName = classifier.GetTemplateParameterName(method);
        if (templateParameterName is null)
        {
            return null;
        }

        var template = TemplateArgumentResolver.FindTemplate(
            model,
            invocation,
            method,
            templateParameterName,
            cancellationToken,
            out var arguments);
        if (template is null)
        {
            return null;
        }

        if (HasEarlierExceptionArgument(
                arguments,
                template.Parameter,
                exceptionArgument,
                known))
        {
            return null;
        }

        // Moving text between #if and #endif would change which build contains it.
        if (invocation.ArgumentList.ContainsDirectives || invocation.ArgumentList.ContainsDiagnostics)
        {
            return null;
        }

        var argumentIndex = PropertyArgumentMapper.IndexOfArgument(arguments, template, exceptionArgument);
        if (!CanSafelyRewriteTemplate(
                root,
                model,
                template.Expression,
                classifier.GetDialect(method),
                LoggingInvocationClassifier.IsNLogType(method.ContainingType),
                classifier.IsZLogger(method),
                valueCount: arguments.FindAll(a =>
                    a.Ordinal > template.Ordinal && PropertyArgumentMapper.IsTemplateValue(a.Parameter)).Count,
                argumentIndex,
                cancellationToken,
                out var hasAlignedHole,
                out var allowsPlainMessageOverload))
        {
            return null;
        }

        if (CrossesConflictingLocalAccess(
                model,
                invocation,
                template.Argument,
                exceptionArgument,
                known,
                cancellationToken))
        {
            return null;
        }

        var moved = MoveException(invocation, template.Argument, exceptionArgument);
        return moved is null
            ? null
            : new FixCandidate(
                new InvocationRewrite(invocation, moved, IsSafe),
                template,
                exceptionArgument,
                hasAlignedHole ? argumentIndex : null);

        bool IsSafe(RewrittenInvocation bound, CancellationToken ct)
        {
            if (bound.ReplacesParamsArray(ct))
            {
                return false;
            }

            var boundTemplateName = new LoggingInvocationClassifier(bound.Known).GetTemplateParameterName(bound.Method);
            return IsMatchingExceptionOverload(
                       method,
                       bound.Method,
                       templateParameterName,
                       boundTemplateName,
                       allowsPlainMessageOverload,
                       bound.Known) &&
                   KeepsParameters(
                       invocation,
                       arguments,
                       template,
                       exceptionArgument,
                       bound,
                       boundTemplateName ?? templateParameterName,
                       bound.Known,
                       ct);
        }
    }

    private static async Task<Document> RemoveHolesAsync(
        Document document,
        List<FixCandidate> fixes,
        CancellationToken cancellationToken)
    {
        var root = await document.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false);
        var model = await document.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false);
        if (root is null || model is null)
        {
            return document;
        }

        var updatedKnown = KnownSymbols.Resolve(model.Compilation, cancellationToken);
        var updatedClassifier = new LoggingInvocationClassifier(updatedKnown);
        var changes = new List<TextChange>();
        var fixesByAnnotation = fixes.ToDictionary(fix => fix.Annotation);
        foreach (var node in root.GetAnnotatedNodes(InvocationAnnotation))
        {
            var fix = fixesByAnnotation[node.GetAnnotations(InvocationAnnotation).Single()];
            if (node is InvocationExpressionSyntax invocation &&
                GetHoleRemoval(root, model, updatedClassifier, invocation, fix, cancellationToken) is { } change)
            {
                changes.Add(change);
            }
        }

        var text = await document.GetTextAsync(cancellationToken).ConfigureAwait(false);
        return document.WithText(text.WithChanges(changes.OrderBy(change => change.Span.Start)));
    }

    private static TextChange? GetHoleRemoval(
        SyntaxNode root,
        SemanticModel model,
        LoggingInvocationClassifier classifier,
        InvocationExpressionSyntax invocation,
        FixCandidate fix,
        CancellationToken cancellationToken)
    {
        var method = LoggingInvocationClassifier.ResolveMethod(model, invocation, cancellationToken);
        if (method is null)
        {
            return null;
        }

        var template = TemplateArgumentResolver.FindTemplate(
            model,
            invocation,
            method,
            classifier.GetTemplateParameterName(method) ?? fix.Template.Parameter.Name,
            cancellationToken);
        if (template is null ||
            !LiteralSpanMapper.TryMap(model, template.Expression, cancellationToken, out var map))
        {
            return null;
        }

        var holes = BoundHoles(MessageTemplateParser.Parse(map.Value, classifier.GetDialect(method)));
        return fix.HoleIndex is { } index &&
               index < holes.Length &&
               TryGetHoleRemovalChange(root, map, holes[index], out var change)
            ? change
            : null;
    }

    private static InvocationExpressionSyntax? MoveException(
        InvocationExpressionSyntax invocation,
        ArgumentSyntax templateArgument,
        ArgumentSyntax exceptionArgument)
    {
        var original = invocation.ArgumentList.Arguments;
        var exceptionIndex = original.IndexOf(exceptionArgument);
        var templateIndex = original.IndexOf(templateArgument);
        if (exceptionIndex <= templateIndex)
        {
            return null;
        }

        var nodes = new List<ArgumentSyntax>(original.Count);
        foreach (var argument in original)
        {
            nodes.Add(argument);
        }

        var separators = new List<SyntaxToken>(original.SeparatorCount);
        foreach (var separator in original.GetSeparators())
        {
            separators.Add(separator);
        }

        var beforeTemplate = templateIndex == 0
            ? invocation.ArgumentList.OpenParenToken
            : separators[templateIndex - 1];
        var templateLineBreak = FindLineBreak(beforeTemplate.TrailingTrivia);
        var indentation = templateLineBreak is null
            ? null
            : FindTrivia(templateArgument.GetLeadingTrivia(), SyntaxKind.WhitespaceTrivia);

        // The argument before the exception now ends the line that the exception ended.
        if (FindLineBreak(exceptionArgument.GetTrailingTrivia()) is { } exceptionLineBreak &&
            FindLineBreak(nodes[exceptionIndex - 1].GetTrailingTrivia()) is null)
        {
            nodes[exceptionIndex - 1] = nodes[exceptionIndex - 1].WithTrailingTrivia(
                nodes[exceptionIndex - 1].GetTrailingTrivia().Add(exceptionLineBreak));
        }

        var moved = RelocateExceptionArgument(original, exceptionIndex, exceptionArgument, indentation);
        nodes.RemoveAt(exceptionIndex);
        separators.RemoveAt(exceptionIndex - 1);
        nodes.Insert(templateIndex, moved);
        // No elastic trivia: the host would format it, and could replace the tabs and line endings of the file.
        separators.Insert(
            templateIndex,
            SyntaxFactory.Token(default, SyntaxKind.CommaToken, [templateLineBreak ?? SyntaxFactory.Space]));

        return invocation.WithArgumentList(
            invocation.ArgumentList.WithArguments(SyntaxFactory.SeparatedList(nodes, separators)));
    }

    private static ArgumentSyntax RelocateExceptionArgument(
        SeparatedSyntaxList<ArgumentSyntax> original,
        int exceptionIndex,
        ArgumentSyntax exceptionArgument,
        SyntaxTrivia? indentation)
    {
        var leading = new List<SyntaxTrivia>();
        var separator = original.GetSeparator(exceptionIndex - 1);
        AppendCommentTrivia(leading, separator.LeadingTrivia);
        AppendCommentTrivia(leading, separator.TrailingTrivia);
        AppendLeadingTrivia(leading, exceptionArgument.GetLeadingTrivia());
        if (exceptionArgument.NameColon is { } nameColon)
        {
            AppendCommentTrivia(leading, nameColon.Name.GetTrailingTrivia());
            AppendCommentTrivia(leading, nameColon.ColonToken.LeadingTrivia);
            AppendCommentTrivia(leading, nameColon.ColonToken.TrailingTrivia);
            AppendCommentTrivia(leading, exceptionArgument.WithNameColon(null).GetLeadingTrivia());
        }

        var trailing = new List<SyntaxTrivia>();
        AppendCommentTrivia(trailing, exceptionArgument.GetTrailingTrivia());
        PromoteSingleLineComments(trailing, leading);

        // The exception takes the template's place on the line, not its own old indentation.
        var firstComment = leading.FindIndex(IsComment);
        leading.RemoveRange(0, firstComment < 0 ? leading.Count : firstComment);
        EnsureLeadingCommentSpacing(leading);
        if (indentation is { } whitespace)
        {
            leading.Insert(0, whitespace);
            if (leading[leading.Count - 1].IsKind(SyntaxKind.EndOfLineTrivia))
            {
                leading.Add(whitespace);
            }
        }

        if (trailing.Count > 0)
        {
            trailing.Insert(0, SyntaxFactory.Space);
        }

        return exceptionArgument.WithNameColon(null)
            .WithLeadingTrivia(SyntaxFactory.TriviaList(leading))
            .WithTrailingTrivia(SyntaxFactory.TriviaList(trailing));
    }

    private static SyntaxTrivia? FindLineBreak(SyntaxTriviaList trivia) =>
        FindTrivia(trivia, SyntaxKind.EndOfLineTrivia);

    private static SyntaxTrivia? FindTrivia(SyntaxTriviaList trivia, SyntaxKind kind)
    {
        foreach (var item in trivia)
        {
            if (item.IsKind(kind))
            {
                return item;
            }
        }

        return null;
    }

    private static void AppendCommentTrivia(List<SyntaxTrivia> comments, SyntaxTriviaList trivia)
    {
        for (var i = 0; i < trivia.Count; i++)
        {
            var item = trivia[i];
            if (!IsComment(item))
            {
                continue;
            }

            comments.Add(item);
            if (item.IsKind(SyntaxKind.SingleLineCommentTrivia))
            {
                comments.Add(i + 1 < trivia.Count && trivia[i + 1].IsKind(SyntaxKind.EndOfLineTrivia)
                    ? trivia[++i]
                    : SyntaxFactory.EndOfLine("\n"));
            }
            else if (!item.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia))
            {
                continue;
            }

            if (i + 1 < trivia.Count && trivia[i + 1].IsKind(SyntaxKind.WhitespaceTrivia))
            {
                comments.Add(trivia[++i]);
            }
        }
    }

    // Roslyn reads `///` and `/** */` as documentation comments even between arguments.
    private static bool IsComment(SyntaxTrivia trivia) =>
        trivia.Kind() is SyntaxKind.SingleLineCommentTrivia or SyntaxKind.MultiLineCommentTrivia
            or SyntaxKind.SingleLineDocumentationCommentTrivia or SyntaxKind.MultiLineDocumentationCommentTrivia;

    private static void AppendLeadingTrivia(List<SyntaxTrivia> comments, SyntaxTriviaList trivia)
    {
        foreach (var item in trivia)
        {
            if (IsComment(item) ||
                item.IsKind(SyntaxKind.EndOfLineTrivia) ||
                item.IsKind(SyntaxKind.WhitespaceTrivia))
            {
                comments.Add(item);
            }
        }
    }

    private static void PromoteSingleLineComments(List<SyntaxTrivia> trailing, List<SyntaxTrivia> leading)
    {
        var kept = new List<SyntaxTrivia>();
        for (var i = 0; i < trailing.Count; i++)
        {
            var item = trailing[i];
            if (!item.IsKind(SyntaxKind.SingleLineCommentTrivia))
            {
                kept.Add(item);
                continue;
            }

            // AppendCommentTrivia always puts a line break after a single-line comment.
            leading.Add(item);
            leading.Add(trailing[++i]);
            if (i + 1 < trailing.Count && trailing[i + 1].IsKind(SyntaxKind.WhitespaceTrivia))
            {
                leading.Add(trailing[++i]);
            }
        }

        trailing.Clear();
        trailing.AddRange(kept);
    }

    private static void EnsureLeadingCommentSpacing(List<SyntaxTrivia> comments)
    {
        if (comments.Count == 0)
        {
            return;
        }

        var last = comments[comments.Count - 1];
        if (last.IsKind(SyntaxKind.EndOfLineTrivia) || last.IsKind(SyntaxKind.WhitespaceTrivia))
        {
            return;
        }

        comments.Add(SyntaxFactory.Space);
    }

    private static PropertyHole[] BoundHoles(ParsedTemplate parsed) =>
        Array.FindAll(parsed.Properties, hole => hole.BindsArgument);

    private static bool TryGetHoleRemovalChange(
        SyntaxNode root,
        TemplateSourceMap map,
        PropertyHole hole,
        out TextChange change)
    {
        var holeSpan = map.TryGetSpan(hole.StartIndex, hole.Length);
        if (holeSpan is null)
        {
            change = default;
            return false;
        }

        // Take one adjoining space with the hole, but never a line break.
        var template = map.Value;
        var end = hole.StartIndex + hole.Length;
        TextSpan? withSpace = null;
        if (hole.StartIndex > 0)
        {
            if (template[hole.StartIndex - 1] is ' ' or '\t')
            {
                withSpace = map.TryGetSpan(hole.StartIndex - 1, hole.Length + 1);
            }
        }
        else if (end < template.Length && template[end] is (' ' or '\t'))
        {
            withSpace = map.TryGetSpan(hole.StartIndex, hole.Length + 1);
        }

        return (withSpace is { } span && TemplateTextRemoval.TryCreate(root, span, out change)) ||
               TemplateTextRemoval.TryCreate(root, holeSpan.Value, out change);
    }

    private static bool CanSafelyRewriteTemplate(
        SyntaxNode root,
        SemanticModel model,
        ExpressionSyntax templateExpression,
        TemplateDialect dialect,
        bool isNLog,
        bool isZLogger,
        int valueCount,
        int argumentIndex,
        CancellationToken cancellationToken,
        out bool hasAlignedHole,
        out bool allowsPlainMessageOverload)
    {
        hasAlignedHole = false;
        allowsPlainMessageOverload = false;
        var isOnlyValue = valueCount == 1;
        var hasMap = LiteralSpanMapper.TryMap(model, templateExpression, cancellationToken, out var map);
        var templateText = hasMap
            ? map.Value
            : model.GetConstantValue(templateExpression, cancellationToken).Value as string;

        if (templateText is null)
        {
            // The holes are only known at runtime, so the exception's hole cannot be removed for the other values.
            return isOnlyValue;
        }

        // Without values, these libraries print `{{` and `}}` as written.
        if (isOnlyValue &&
            (dialect == TemplateDialect.MicrosoftOrNLog || isZLogger) &&
            (templateText.Contains("{{") || templateText.Contains("}}")))
        {
            return false;
        }

        var parsed = MessageTemplateParser.Parse(templateText, dialect);
        if (dialect == TemplateDialect.MicrosoftOrNLog && parsed.HasUnrecognizedHole)
        {
            return false;
        }

        var holes = BoundHoles(parsed);
        if (holes.Length == 0)
        {
            allowsPlainMessageOverload = true;
            return true;
        }

        hasAlignedHole = argumentIndex >= 0 && argumentIndex < holes.Length;
        if (hasAlignedHole)
        {
            if (!hasMap ||
                !TryGetHoleRemovalChange(root, map, holes[argumentIndex], out _))
            {
                return false;
            }

            if (holes.Length == 1)
            {
                allowsPlainMessageOverload = true;
            }
        }

        if (parsed.PositionalProperties is not null)
        {
            if (hasAlignedHole)
            {
                if (!holes[argumentIndex].TryGetPositionalIndex(out var removedIndex) ||
                    removedIndex != argumentIndex)
                {
                    return false;
                }
            }

            for (var i = 0; i < holes.Length; i++)
            {
                if (hasAlignedHole && i == argumentIndex)
                {
                    continue;
                }

                if (holes[i].TryGetPositionalIndex(out var index) && index >= argumentIndex)
                {
                    return false;
                }
            }

            return true;
        }

        if (!hasAlignedHole)
        {
            return true;
        }

        // Mixed templates bind by occurrence order, so removing the last named hole turns
        // the template all-positional (bound by numeric index). Only allow the move if every
        // remaining hole's numeric index equals its new post-removal occurrence ordinal.
        var newOrdinal = 0;
        var allRemainingPositional = true;
        var matchesNewOrdinals = true;
        for (var i = 0; i < holes.Length; i++)
        {
            if (i == argumentIndex)
            {
                continue;
            }

            if (!holes[i].TryGetPositionalIndex(out var index))
            {
                allRemainingPositional = false;
                break;
            }

            if (index != newOrdinal)
            {
                matchesNewOrdinals = false;
            }

            newOrdinal++;
        }

        // NLog formats by index, and so prints named holes verbatim, once the first hole is positional.
        if (isNLog && !allRemainingPositional && holes[argumentIndex == 0 ? 1 : 0].IsPositional)
        {
            return false;
        }

        // Serilog captures values without a hole, but only while the template has a named hole.
        if (dialect == TemplateDialect.Serilog && allRemainingPositional && valueCount > holes.Length)
        {
            return false;
        }

        return !allRemainingPositional || matchesNewOrdinals;
    }

    private static bool CrossesConflictingLocalAccess(
        SemanticModel model,
        InvocationExpressionSyntax invocation,
        ArgumentSyntax templateArgument,
        ArgumentSyntax exceptionArgument,
        KnownSymbols known,
        CancellationToken cancellationToken)
    {
        var arguments = invocation.ArgumentList.Arguments;
        var templateIndex = arguments.IndexOf(templateArgument);
        var exceptionIndex = arguments.IndexOf(exceptionArgument);

        var exceptionFlow = model.AnalyzeDataFlow(exceptionArgument.Expression);
        if (exceptionFlow is null || !exceptionFlow.Succeeded)
        {
            return true;
        }

        HashSet<ISymbol>? readByException = null;
        foreach (var symbol in exceptionFlow.ReadInside)
        {
            (readByException ??= new HashSet<ISymbol>(SymbolEqualityComparer.Default)).Add(symbol);
        }

        foreach (var symbol in exceptionFlow.CapturedInside)
        {
            (readByException ??= new HashSet<ISymbol>(SymbolEqualityComparer.Default)).Add(symbol);
        }

        HashSet<ISymbol>? writtenByException = null;
        foreach (var symbol in exceptionFlow.WrittenInside)
        {
            (writtenByException ??= new HashSet<ISymbol>(SymbolEqualityComparer.Default)).Add(symbol);
        }

        var exceptionRunsCode = CodeIn(exceptionArgument.Expression).Any();
        for (var i = templateIndex; i < exceptionIndex; i++)
        {
            var argFlow = model.AnalyzeDataFlow(arguments[i].Expression);
            if (argFlow is null || !argFlow.Succeeded)
            {
                return true;
            }

            // Side effects make the order observable, as does reading a value that a call can change.
            var argumentRunsCode = CodeIn(arguments[i].Expression).Any();
            if ((exceptionRunsCode && argumentRunsCode) ||
                CanChange(model, exceptionArgument.Expression, arguments[i].Expression, known, cancellationToken) ||
                CanChange(model, arguments[i].Expression, exceptionArgument.Expression, known, cancellationToken))
            {
                return true;
            }

            if (readByException is not null)
            {
                foreach (var symbol in argFlow.VariablesDeclared)
                {
                    if (readByException.Contains(symbol))
                    {
                        return true;
                    }
                }

                foreach (var symbol in argFlow.WrittenInside)
                {
                    if (readByException.Contains(symbol))
                    {
                        return true;
                    }
                }
            }

            if (writtenByException is not null)
            {
                foreach (var symbol in argFlow.ReadInside)
                {
                    if (writtenByException.Contains(symbol))
                    {
                        return true;
                    }
                }

                foreach (var symbol in argFlow.WrittenInside)
                {
                    if (writtenByException.Contains(symbol))
                    {
                        return true;
                    }
                }

                foreach (var symbol in argFlow.CapturedInside)
                {
                    if (writtenByException.Contains(symbol))
                    {
                        return true;
                    }
                }
            }
        }

        return false;
    }

    // Code can change everything except constants, readonly fields, inner exceptions, and variables that no lambda or
    // local function assigns.
    private static bool CanChange(
        SemanticModel model,
        ExpressionSyntax caller,
        ExpressionSyntax reader,
        KnownSymbols known,
        CancellationToken cancellationToken)
    {
        if (!CodeIn(caller).Any(node => !IsExceptionMember(model, node, known)))
        {
            return false;
        }

        var locals = new HashSet<ISymbol>(SymbolEqualityComparer.Default);
        foreach (var node in reader.DescendantNodesAndSelf(node => node is not AnonymousFunctionExpressionSyntax))
        {
            if (node is ElementAccessExpressionSyntax or ElementBindingExpressionSyntax or ListPatternSyntax)
            {
                return true;
            }

            switch (node is IdentifierNameSyntax ? model.GetSymbolInfo(node, cancellationToken).Symbol : null)
            {
                case IPropertySymbol property
                    when property.Name != "InnerException" || !IsExceptionMember(model, node, known):
                case IFieldSymbol { IsConst: false } field when !field.IsReadOnly ||
                                                                reader
                                                                        .FirstAncestorOrSelf<
                                                                            ConstructorDeclarationSyntax>()
                                                                    is not null:
                // The parameter of a primary constructor is a field in the rest of the type.
                case IParameterSymbol
                    {
                        ContainingSymbol: IMethodSymbol { MethodKind: MethodKind.Constructor } constructor
                    }
                    when constructor.DeclaringSyntaxReferences.Any(r => r.GetSyntax() is TypeDeclarationSyntax):
                    return true;
                case { Kind: SymbolKind.Local or SymbolKind.Parameter } local:
                    locals.Add(local);
                    break;
            }
        }

        return locals.Count > 0 && IsAssignedByNestedFunction(model, reader, locals, cancellationToken);
    }

    private static bool IsAssignedByNestedFunction(
        SemanticModel model,
        ExpressionSyntax expression,
        HashSet<ISymbol> locals,
        CancellationToken cancellationToken)
    {
        SyntaxNode? member = expression.FirstAncestorOrSelf<MemberDeclarationSyntax>();
        foreach (var node in (member is GlobalStatementSyntax ? member.Parent! : member)?.DescendantNodes() ?? [])
        {
            cancellationToken.ThrowIfCancellationRequested();
            // Each data flow analysis walks the whole member, so skip the functions that cannot assign the locals.
            if (node is not (AnonymousFunctionExpressionSyntax or QueryExpressionSyntax
                    or LocalFunctionStatementSyntax) ||
                (!node.ContainsDiagnostics && !node.DescendantNodes().Any(IsLocal)))
            {
                continue;
            }

            var flow = node switch
            {
                AnonymousFunctionExpressionSyntax or QueryExpressionSyntax =>
                    model.AnalyzeDataFlow((ExpressionSyntax)node),
                LocalFunctionStatementSyntax { Body: { } body } => model.AnalyzeDataFlow(body),
                LocalFunctionStatementSyntax { ExpressionBody.Expression: { } body } => model.AnalyzeDataFlow(body),
                _ => null
            };
            // The function around the logging call declares some of the locals itself.
            if (flow is not null &&
                (!flow.Succeeded ||
                 locals.Except(flow.VariablesDeclared, SymbolEqualityComparer.Default)
                     .Any(local => flow.WrittenInside.Contains(local!, SymbolEqualityComparer.Default))))
            {
                return true;
            }
        }

        return false;

        // A name without a symbol, as in unfinished code, can still be one of the locals.
        bool IsLocal(SyntaxNode node) =>
            node is IdentifierNameSyntax name &&
            locals.Any(local => local.Name == name.Identifier.ValueText) &&
            (model.GetSymbolInfo(name, cancellationToken).Symbol is not { } symbol || locals.Contains(symbol));
    }

    // `ex.InnerException`, `ex.GetBaseException()`, and `new TimeoutException()` have no effect on other values.
    private static bool IsExceptionMember(SemanticModel model, SyntaxNode node, KnownSymbols known) =>
        model.GetSymbolInfo(node).Symbol is { ContainingType: { } type } member &&
        LoggerMessageParameterMapper.IsException(type, known) &&
        !SymbolEqualityComparer.Default.Equals(member.ContainingAssembly, model.Compilation.Assembly);

    // Calls, writes, and throws. A lambda does not run where it is written.
    private static IEnumerable<SyntaxNode> CodeIn(ExpressionSyntax expression) =>
        expression.DescendantNodesAndSelf(node => node is not AnonymousFunctionExpressionSyntax)
            .Where(node => node is BaseObjectCreationExpressionSyntax or AwaitExpressionSyntax
                               or AssignmentExpressionSyntax or ThrowExpressionSyntax or InvocationExpressionSyntax
                               {
                                   Expression: not IdentifierNameSyntax { Identifier.ValueText: "nameof" }
                               } ||
                           node.Kind() is SyntaxKind.PreIncrementExpression or SyntaxKind.PostIncrementExpression
                               or SyntaxKind.PreDecrementExpression or SyntaxKind.PostDecrementExpression);

    // Without its exception, `Audit(string template, int eventId, params object[] values)` can become an overload
    // that has no `eventId` and logs it as the first value.
    private static bool KeepsParameters(
        InvocationExpressionSyntax invocation,
        List<BoundTemplateArgument> arguments,
        BoundTemplateArgument template,
        ArgumentSyntax exceptionArgument,
        RewrittenInvocation bound,
        string boundTemplateName,
        KnownSymbols boundKnown,
        CancellationToken cancellationToken)
    {
        // The exception now takes the place of the template in the argument list.
        var index = invocation.ArgumentList.Arguments.IndexOf(template.Argument);
        var movedException = bound.Syntax.ArgumentList.Arguments[index];
        var movedTemplate = bound.Syntax.ArgumentList.Arguments[index + 1];
        var movedArguments =
            TemplateArgumentResolver.MapArguments(bound.Model, bound.Syntax, bound.Method, cancellationToken);
        return movedArguments.Any(argument => argument.Argument == movedException &&
                                              LoggerMessageParameterMapper.IsException(argument.Parameter.Type,
                                                  boundKnown)) &&
               movedArguments.Any(argument => argument.Argument == movedTemplate &&
                                              argument.Parameter.Name == boundTemplateName) &&
               LaterArguments(arguments.FindAll(argument => argument.Argument != exceptionArgument), template.Argument)
                   .SequenceEqual(LaterArguments(movedArguments, movedTemplate));

        static IEnumerable<(string?, bool, string)> LaterArguments(
            List<BoundTemplateArgument> arguments, ArgumentSyntax template)
        {
            var ordinal = arguments.Find(argument => argument.Argument == template)?.Ordinal ?? 0;
            return arguments.Where(argument => argument.Ordinal > ordinal)
                .OrderBy(argument => argument.Ordinal)
                .Select(argument => (
                    PropertyArgumentMapper.IsTemplateValue(argument.Parameter) ? null : argument.Parameter.Name,
                    argument.Parameter.IsParams && !argument.ExpandedParamsElement,
                    argument.Expression.ToString()));
        }
    }

    private static bool IsMatchingExceptionOverload(
        IMethodSymbol originalMethod,
        IMethodSymbol movedMethod,
        string originalTemplateParameterName,
        string? movedTemplateParameterName,
        bool allowsPlainMessageOverload,
        KnownSymbols known)
    {
        if (movedTemplateParameterName is null &&
            (!allowsPlainMessageOverload ||
             movedMethod.Name != originalMethod.Name ||
             movedMethod.ContainingType?.MetadataName != originalMethod.ContainingType?.MetadataName))
        {
            return false;
        }

        var followsException = false;
        foreach (var parameter in movedMethod.Parameters)
        {
            if (parameter.Name == (movedTemplateParameterName ?? originalTemplateParameterName))
            {
                return followsException &&
                       (movedTemplateParameterName is not null ||
                        parameter.Type.SpecialType == SpecialType.System_String);
            }

            followsException |= LoggerMessageParameterMapper.IsException(parameter.Type, known);
        }

        return false;
    }

    private static bool HasEarlierExceptionArgument(
        List<BoundTemplateArgument> arguments,
        IParameterSymbol templateParameter,
        ArgumentSyntax exceptionArgument,
        KnownSymbols known)
    {
        foreach (var argument in arguments)
        {
            if (argument.Argument == exceptionArgument)
            {
                continue;
            }

            if (argument.Parameter.Ordinal < templateParameter.Ordinal &&
                LoggerMessageParameterMapper.IsException(argument.Parameter.Type, known))
            {
                return true;
            }
        }

        return false;
    }

    private sealed class FixCandidate(
        InvocationRewrite rewrite,
        BoundTemplateArgument template,
        ArgumentSyntax exceptionArgument,
        int? holeIndex)
    {
        public SyntaxAnnotation Annotation { get; } = new(InvocationAnnotation);

        public InvocationRewrite Rewrite { get; } = rewrite;

        public BoundTemplateArgument Template { get; } = template;

        public ArgumentSyntax ExceptionArgument { get; } = exceptionArgument;

        /// <summary>The hole to remove with the exception, if it has one.</summary>
        public int? HoleIndex { get; } = holeIndex;
    }
}
