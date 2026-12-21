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
    private static readonly SyntaxAnnotation InvocationAnnotation = new("AASL0005.invocation");

    public override ImmutableArray<string> FixableDiagnosticIds =>
        ImmutableArray.Create(DiagnosticIds.ExceptionPassedAsTemplateArgument);

    public override FixAllProvider GetFixAllProvider() => WellKnownFixAllProviders.BatchFixer;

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
            if (await GetFixCandidateAsync(
                    context.Document,
                    root,
                    model,
                    known,
                    classifier,
                    diagnostic,
                    context.CancellationToken).ConfigureAwait(false) is null)
            {
                continue;
            }

            context.RegisterCodeFix(
                CodeAction.Create(
                    "Pass exception to the exception argument",
                    ct => ApplyAsync(context.Document, diagnostic, ct),
                    nameof(MoveExceptionArgumentCodeFixProvider)),
                diagnostic);
        }
    }

    private static async Task<Document> ApplyAsync(
        Document document,
        Diagnostic diagnostic,
        CancellationToken cancellationToken)
    {
        var root = await document.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false);
        var model = await document.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false);
        if (root is null || model is null)
        {
            return document;
        }

        var known = KnownSymbols.Resolve(model.Compilation, cancellationToken);
        var classifier = new LoggingInvocationClassifier(known);
        var candidate = await GetFixCandidateAsync(
                document,
                root,
                model,
                known,
                classifier,
                diagnostic,
                cancellationToken)
            .ConfigureAwait(false);
        if (candidate is null)
        {
            return document;
        }

        var fix = candidate.Value;
        var arguments = TemplateArgumentResolver.MapArguments(
            model,
            fix.Invocation,
            fix.Method,
            cancellationToken);
        var holeIndex = HoleIndexForException(arguments, fix.Template, fix.ExceptionArgument);

        var annotated = fix.MovedInvocation.WithAdditionalAnnotations(InvocationAnnotation);
        var updatedRoot = root.ReplaceNode(fix.Invocation, annotated);
        var updatedDocument = document.WithSyntaxRoot(updatedRoot);
        if (holeIndex < 0)
        {
            return updatedDocument;
        }

        return await RemoveHoleAsync(
                updatedDocument,
                holeIndex,
                fix.Template.Parameter.Name,
                cancellationToken)
            .ConfigureAwait(false);
    }

    private static async Task<FixCandidate?> GetFixCandidateAsync(
        Document document,
        SyntaxNode root,
        SemanticModel model,
        KnownSymbols known,
        LoggingInvocationClassifier classifier,
        Diagnostic diagnostic,
        CancellationToken cancellationToken)
    {
        var invocation = FindInvocation(root, diagnostic.Location.SourceSpan);
        if (invocation is null)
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

        var exceptionArgument = FindExceptionArgument(invocation, diagnostic.Location.SourceSpan);
        if (exceptionArgument is null ||
            HasEarlierExceptionArgument(
                arguments,
                template.Value.Parameter,
                exceptionArgument,
                known))
        {
            return null;
        }

        var holeIndex = HoleIndexForException(arguments, template.Value, exceptionArgument);
        if (!CanSafelyRewriteTemplate(
                root,
                model,
                template.Value.Expression,
                holeIndex,
                cancellationToken,
                out var allowsPlainMessageOverload))
        {
            return null;
        }

        if (CrossesConflictingLocalAccess(
                model,
                invocation,
                template.Value.Argument,
                exceptionArgument))
        {
            return null;
        }

        var moved = MoveException(invocation, template.Value.Argument, exceptionArgument);
        if (moved is null ||
            !await BindsToExceptionOverloadAsync(
                document,
                root,
                model,
                invocation,
                method,
                moved,
                templateParameterName,
                allowsPlainMessageOverload,
                classifier,
                known,
                cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        return new FixCandidate(invocation, method, template.Value, exceptionArgument, moved);
    }

    private static async Task<Document> RemoveHoleAsync(
        Document document,
        int holeIndex,
        string fallbackTemplateParameterName,
        CancellationToken cancellationToken)
    {
        var root = await document.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false);
        var model = await document.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false);
        InvocationExpressionSyntax? invocation = null;
        if (root is not null)
        {
            foreach (var node in root.GetAnnotatedNodes(InvocationAnnotation))
            {
                if (node is InvocationExpressionSyntax annotated)
                {
                    invocation = annotated;
                    break;
                }
            }
        }

        if (root is null || model is null || invocation is null)
        {
            return document;
        }

        var method = LoggingInvocationClassifier.ResolveMethod(model, invocation, cancellationToken);
        if (method is null)
        {
            return document;
        }

        var updatedKnown = KnownSymbols.Resolve(model.Compilation, cancellationToken);
        var updatedClassifier = new LoggingInvocationClassifier(updatedKnown);
        var templateParameterName = updatedClassifier.GetTemplateParameterName(method) ??
                                    fallbackTemplateParameterName;

        var template = TemplateArgumentResolver.FindTemplate(
            model,
            invocation,
            method,
            templateParameterName,
            cancellationToken);
        if (template is null ||
            !LiteralSpanMapper.TryMap(model, template.Value.Expression, cancellationToken, out var map))
        {
            return document;
        }

        var parsed = MessageTemplateParser.Parse(map.Value);
        if (holeIndex >= parsed.Properties.Length)
        {
            return document;
        }

        var hole = parsed.Properties[holeIndex];
        if (!TryGetHoleRemovalChange(root, map, hole, out var change))
        {
            return document;
        }

        var text = await document.GetTextAsync(cancellationToken).ConfigureAwait(false);
        return document.WithText(text.WithChanges(change));
    }

    private static InvocationExpressionSyntax? MoveException(
        InvocationExpressionSyntax invocation,
        ArgumentSyntax templateArgument,
        ArgumentSyntax exceptionArgument)
    {
        var original = invocation.ArgumentList.Arguments;
        var exceptionIndex = original.IndexOf(exceptionArgument);
        var templateIndex = original.IndexOf(templateArgument);
        if (exceptionIndex < 0 || templateIndex < 0 || exceptionIndex <= templateIndex)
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

        var moved = RelocateExceptionArgument(original, exceptionIndex, exceptionArgument);
        nodes.RemoveAt(exceptionIndex);
        separators.RemoveAt(exceptionIndex - 1);
        nodes.Insert(templateIndex, moved);
        separators.Insert(
            templateIndex,
            SyntaxFactory.Token(SyntaxKind.CommaToken).WithTrailingTrivia(SyntaxFactory.Space));

        return invocation.WithArgumentList(
            invocation.ArgumentList.WithArguments(SyntaxFactory.SeparatedList(nodes, separators)));
    }

    private static ArgumentSyntax RelocateExceptionArgument(
        SeparatedSyntaxList<ArgumentSyntax> original,
        int exceptionIndex,
        ArgumentSyntax exceptionArgument)
    {
        var leading = new List<SyntaxTrivia>();
        if (exceptionIndex > 0)
        {
            AppendCommentTrivia(leading, original.GetSeparator(exceptionIndex - 1).TrailingTrivia);
        }

        AppendLeadingTrivia(leading, exceptionArgument.GetLeadingTrivia());

        var trailing = new List<SyntaxTrivia>();
        AppendCommentTrivia(trailing, exceptionArgument.GetTrailingTrivia());
        PromoteSingleLineComments(trailing, leading);
        EnsureLeadingCommentSpacing(leading);
        EnsureTrailingCommentSpacing(trailing);

        return exceptionArgument.WithNameColon(null)
            .WithLeadingTrivia(SyntaxFactory.TriviaList(leading))
            .WithTrailingTrivia(SyntaxFactory.TriviaList(trailing));
    }

    private static void AppendCommentTrivia(List<SyntaxTrivia> comments, SyntaxTriviaList trivia)
    {
        for (var i = 0; i < trivia.Count; i++)
        {
            var item = trivia[i];
            if (!item.IsKind(SyntaxKind.MultiLineCommentTrivia) &&
                !item.IsKind(SyntaxKind.SingleLineCommentTrivia))
            {
                continue;
            }

            comments.Add(item);
            if (!item.IsKind(SyntaxKind.SingleLineCommentTrivia))
            {
                continue;
            }

            if (i + 1 < trivia.Count && trivia[i + 1].IsKind(SyntaxKind.EndOfLineTrivia))
            {
                comments.Add(trivia[++i]);
                if (i + 1 < trivia.Count && trivia[i + 1].IsKind(SyntaxKind.WhitespaceTrivia))
                {
                    comments.Add(trivia[++i]);
                }
            }
            else
            {
                comments.Add(SyntaxFactory.EndOfLine("\n"));
            }
        }
    }

    private static void AppendLeadingTrivia(List<SyntaxTrivia> comments, SyntaxTriviaList trivia)
    {
        foreach (var item in trivia)
        {
            if (item.IsKind(SyntaxKind.MultiLineCommentTrivia) ||
                item.IsKind(SyntaxKind.SingleLineCommentTrivia) ||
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
                if (!item.IsKind(SyntaxKind.EndOfLineTrivia))
                {
                    kept.Add(item);
                }

                continue;
            }

            leading.Add(item);
            if (i + 1 < trailing.Count && trailing[i + 1].IsKind(SyntaxKind.EndOfLineTrivia))
            {
                leading.Add(trailing[++i]);
                if (i + 1 < trailing.Count && trailing[i + 1].IsKind(SyntaxKind.WhitespaceTrivia))
                {
                    leading.Add(trailing[++i]);
                }
            }
            else
            {
                leading.Add(SyntaxFactory.EndOfLine("\n"));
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

        comments.Add(last.IsKind(SyntaxKind.SingleLineCommentTrivia)
            ? SyntaxFactory.EndOfLine("\n")
            : SyntaxFactory.Space);
    }

    private static void EnsureTrailingCommentSpacing(List<SyntaxTrivia> comments)
    {
        if (comments.Count == 0)
        {
            return;
        }

        if (!comments[0].IsKind(SyntaxKind.WhitespaceTrivia) &&
            !comments[0].IsKind(SyntaxKind.EndOfLineTrivia))
        {
            comments.Insert(0, SyntaxFactory.Space);
        }

        var last = comments[comments.Count - 1];
        if (last.IsKind(SyntaxKind.SingleLineCommentTrivia))
        {
            comments.Add(SyntaxFactory.EndOfLine("\n"));
        }
    }

    private static int HoleIndexForException(
        List<BoundTemplateArgument> arguments,
        BoundTemplateArgument template,
        ArgumentSyntax exceptionArgument) =>
        PropertyArgumentMapper.IndexOfArgument(arguments, template, exceptionArgument);

    private static bool TryGetHoleRemovalChange(
        SyntaxNode root,
        TemplateSourceMap map,
        PropertyHole hole,
        out TextChange change)
    {
        var holeSpan = map.TryGetSpan(hole.StartIndex, hole.Length);
        if (holeSpan is null || !IsWithinSingleToken(root, holeSpan.Value))
        {
            change = default;
            return false;
        }

        var template = map.Value;
        var chosenSpan = holeSpan.Value;
        if (hole.StartIndex > 0 && char.IsWhiteSpace(template[hole.StartIndex - 1]))
        {
            var withLeading = map.TryGetSpan(hole.StartIndex - 1, hole.Length + 1);
            if (withLeading is not null && IsWithinSingleToken(root, withLeading.Value))
            {
                chosenSpan = withLeading.Value;
            }
        }
        else if (hole.StartIndex + hole.Length < template.Length &&
                 char.IsWhiteSpace(template[hole.StartIndex + hole.Length]))
        {
            var withTrailing = map.TryGetSpan(hole.StartIndex, hole.Length + 1);
            if (withTrailing is not null && IsWithinSingleToken(root, withTrailing.Value))
            {
                chosenSpan = withTrailing.Value;
            }
        }

        return TryBuildTokenEdit(root, chosenSpan, out change) ||
               (chosenSpan != holeSpan.Value && TryBuildTokenEdit(root, holeSpan.Value, out change));
    }

    private static bool TryBuildTokenEdit(SyntaxNode root, TextSpan span, out TextChange change)
    {
        var token = root.FindToken(span.Start);
        if (!token.Span.Contains(span))
        {
            change = default;
            return false;
        }

        if (token.IsKind(SyntaxKind.InterpolatedStringTextToken))
        {
            change = new TextChange(span, string.Empty);
            return true;
        }

        var relativeStart = span.Start - token.SpanStart;
        var editedText = token.Text.Remove(relativeStart, span.Length);

        // Removing the full contents of a single-line raw string (e.g. `"""{Error}"""`)
        // joins the delimiters into invalid `""""""` (CS8997); replace with `""`.
        if (token.IsKind(SyntaxKind.SingleLineRawStringLiteralToken) && IsAllQuotes(editedText))
        {
            change = new TextChange(token.Span, "\"\"");
            return true;
        }

        var reparsed = SyntaxFactory.ParseToken(editedText);
        if (reparsed.ContainsDiagnostics ||
            reparsed.Span.Length != editedText.Length ||
            !reparsed.IsKind(token.Kind()))
        {
            change = default;
            return false;
        }

        change = new TextChange(span, string.Empty);
        return true;
    }

    private static bool IsAllQuotes(string text)
    {
        if (text.Length == 0)
        {
            return false;
        }

        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] != '"')
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsWithinSingleToken(SyntaxNode root, TextSpan span)
    {
        var token = root.FindToken(span.Start);
        return token.Span.Contains(span);
    }

    private static bool CanSafelyRewriteTemplate(
        SyntaxNode root,
        SemanticModel model,
        ExpressionSyntax templateExpression,
        int holeIndex,
        CancellationToken cancellationToken,
        out bool allowsPlainMessageOverload)
    {
        allowsPlainMessageOverload = false;
        var hasMap = LiteralSpanMapper.TryMap(model, templateExpression, cancellationToken, out var map);
        string? templateText;
        if (hasMap)
        {
            templateText = map.Value;
        }
        else
        {
            var constant = model.GetConstantValue(templateExpression, cancellationToken);
            templateText = constant.HasValue ? constant.Value as string : null;
        }

        if (templateText is null)
        {
            return true;
        }

        var parsed = MessageTemplateParser.Parse(templateText);
        if (parsed.Properties.Length == 0)
        {
            allowsPlainMessageOverload = true;
            return true;
        }

        var hasAlignedHole = holeIndex >= 0 && holeIndex < parsed.Properties.Length;
        if (hasAlignedHole)
        {
            if (!hasMap ||
                !map.AllowRewrite ||
                !TryGetHoleRemovalChange(root, map, parsed.Properties[holeIndex], out _))
            {
                return false;
            }

            if (parsed.Properties.Length == 1)
            {
                allowsPlainMessageOverload = true;
            }
        }

        if (parsed.PositionalProperties is not null)
        {
            if (hasAlignedHole)
            {
                if (!parsed.Properties[holeIndex].TryGetPositionalIndex(out var removedIndex) ||
                    removedIndex != holeIndex)
                {
                    return false;
                }
            }

            for (var i = 0; i < parsed.Properties.Length; i++)
            {
                if (hasAlignedHole && i == holeIndex)
                {
                    continue;
                }

                if (parsed.Properties[i].TryGetPositionalIndex(out var index) && index >= holeIndex)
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
        for (var i = 0; i < parsed.Properties.Length; i++)
        {
            if (i == holeIndex)
            {
                continue;
            }

            if (!parsed.Properties[i].TryGetPositionalIndex(out var index))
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

        return !(newOrdinal > 0 && allRemainingPositional && !matchesNewOrdinals);
    }

    private static bool CrossesConflictingLocalAccess(
        SemanticModel model,
        InvocationExpressionSyntax invocation,
        ArgumentSyntax templateArgument,
        ArgumentSyntax exceptionArgument)
    {
        var arguments = invocation.ArgumentList.Arguments;
        var templateIndex = arguments.IndexOf(templateArgument);
        var exceptionIndex = arguments.IndexOf(exceptionArgument);
        if (templateIndex < 0 || exceptionIndex <= templateIndex)
        {
            return false;
        }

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

        if (readByException is null && writtenByException is null)
        {
            return false;
        }

        for (var i = templateIndex; i < exceptionIndex; i++)
        {
            var argFlow = model.AnalyzeDataFlow(arguments[i].Expression);
            if (argFlow is null || !argFlow.Succeeded)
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

    private static async Task<bool> BindsToExceptionOverloadAsync(
        Document document,
        SyntaxNode root,
        SemanticModel model,
        InvocationExpressionSyntax originalInvocation,
        IMethodSymbol originalMethod,
        InvocationExpressionSyntax movedInvocation,
        string originalTemplateParameterName,
        bool allowsPlainMessageOverload,
        LoggingInvocationClassifier classifier,
        KnownSymbols known,
        CancellationToken cancellationToken)
    {
        if (IsInsideConditionalAccessChain(originalInvocation))
        {
            var annotated = movedInvocation.WithAdditionalAnnotations(InvocationAnnotation);
            var updatedDocument = document.WithSyntaxRoot(root.ReplaceNode(originalInvocation, annotated));
            var updatedRoot = await updatedDocument.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false);
            var updatedModel = await updatedDocument.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false);
            if (updatedRoot is null || updatedModel is null)
            {
                return false;
            }

            InvocationExpressionSyntax? updatedInvocation = null;
            foreach (var node in updatedRoot.GetAnnotatedNodes(InvocationAnnotation))
            {
                if (node is InvocationExpressionSyntax candidate)
                {
                    updatedInvocation = candidate;
                    break;
                }
            }

            if (updatedInvocation is null ||
                updatedModel.GetSymbolInfo(updatedInvocation, cancellationToken).Symbol is not IMethodSymbol
                    updatedMethod)
            {
                return false;
            }

            var updatedKnown = KnownSymbols.Resolve(updatedModel.Compilation, cancellationToken);
            var updatedClassifier = new LoggingInvocationClassifier(updatedKnown);
            return IsMatchingExceptionOverload(
                originalMethod,
                updatedMethod,
                originalTemplateParameterName,
                allowsPlainMessageOverload,
                updatedClassifier,
                updatedKnown);
        }

        var speculative = model.GetSpeculativeSymbolInfo(
            originalInvocation.SpanStart,
            movedInvocation,
            SpeculativeBindingOption.BindAsExpression);
        return speculative.Symbol is IMethodSymbol movedMethod &&
               IsMatchingExceptionOverload(
                   originalMethod,
                   movedMethod,
                   originalTemplateParameterName,
                   allowsPlainMessageOverload,
                   classifier,
                   known);
    }

    private static bool IsInsideConditionalAccessChain(InvocationExpressionSyntax invocation)
    {
        SyntaxNode? current = invocation;
        while (current.Parent is not null)
        {
            if (current.Parent is ConditionalAccessExpressionSyntax conditional &&
                ReferenceEquals(conditional.WhenNotNull, current))
            {
                return true;
            }

            if (current.Parent is not MemberAccessExpressionSyntax &&
                current.Parent is not InvocationExpressionSyntax &&
                current.Parent is not ElementAccessExpressionSyntax &&
                current.Parent is not PostfixUnaryExpressionSyntax &&
                current.Parent is not ConditionalAccessExpressionSyntax)
            {
                return false;
            }

            current = current.Parent;
        }

        return false;
    }

    private static bool IsMatchingExceptionOverload(
        IMethodSymbol originalMethod,
        IMethodSymbol movedMethod,
        string originalTemplateParameterName,
        bool allowsPlainMessageOverload,
        LoggingInvocationClassifier classifier,
        KnownSymbols known)
    {
        var templateParameterName = classifier.GetTemplateParameterName(movedMethod);
        var requireStringTemplateParameter = false;
        if (templateParameterName is null)
        {
            if (!allowsPlainMessageOverload ||
                movedMethod.Name != originalMethod.Name ||
                movedMethod.ContainingType?.MetadataName != originalMethod.ContainingType?.MetadataName)
            {
                return false;
            }

            templateParameterName = originalTemplateParameterName;
            requireStringTemplateParameter = true;
        }

        var templateOrdinal = -1;
        foreach (var parameter in movedMethod.Parameters)
        {
            if (parameter.Name == templateParameterName)
            {
                if (requireStringTemplateParameter && parameter.Type.SpecialType != SpecialType.System_String)
                {
                    return false;
                }

                templateOrdinal = parameter.Ordinal;
                break;
            }
        }

        if (templateOrdinal <= 0)
        {
            return false;
        }

        foreach (var parameter in movedMethod.Parameters)
        {
            if (parameter.Ordinal >= templateOrdinal)
            {
                break;
            }

            if (LoggerMessageParameterMapper.IsException(parameter.Type, known))
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasEarlierExceptionArgument(
        List<BoundTemplateArgument> arguments,
        IParameterSymbol templateParameter,
        ArgumentSyntax exceptionArgument,
        KnownSymbols known)
    {
        if (known.Exception is null)
        {
            return false;
        }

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

    private static ArgumentSyntax? FindExceptionArgument(InvocationExpressionSyntax invocation, TextSpan span)
    {
        foreach (var argument in invocation.ArgumentList.Arguments)
        {
            if (argument.Expression.Span.Contains(span) || span.Contains(argument.Expression.Span))
            {
                return argument;
            }
        }

        return null;
    }

    private static InvocationExpressionSyntax? FindInvocation(SyntaxNode root, TextSpan span)
    {
        var node = root.FindNode(span, getInnermostNodeForTie: true);
        return node as InvocationExpressionSyntax ?? node.FirstAncestorOrSelf<InvocationExpressionSyntax>();
    }

    private readonly struct FixCandidate
    {
        public FixCandidate(
            InvocationExpressionSyntax invocation,
            IMethodSymbol method,
            BoundTemplateArgument template,
            ArgumentSyntax exceptionArgument,
            InvocationExpressionSyntax movedInvocation)
        {
            Invocation = invocation;
            Method = method;
            Template = template;
            ExceptionArgument = exceptionArgument;
            MovedInvocation = movedInvocation;
        }

        public InvocationExpressionSyntax Invocation { get; }

        public IMethodSymbol Method { get; }

        public BoundTemplateArgument Template { get; }

        public ArgumentSyntax ExceptionArgument { get; }

        public InvocationExpressionSyntax MovedInvocation { get; }
    }
}
