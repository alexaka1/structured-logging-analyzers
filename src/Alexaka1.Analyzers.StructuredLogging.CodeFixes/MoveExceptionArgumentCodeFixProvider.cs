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
            if (GetFixCandidate(root, model, known, classifier, diagnostic, context.CancellationToken) is null)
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
        var candidate = GetFixCandidate(root, model, known, classifier, diagnostic, cancellationToken);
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
        var argumentIndex = ArgumentIndexOfException(arguments, fix.Template, fix.ExceptionArgument);

        var annotated = fix.MovedInvocation.WithAdditionalAnnotations(InvocationAnnotation);
        var updatedRoot = root.ReplaceNode(fix.Invocation, annotated);
        var updatedDocument = document.WithSyntaxRoot(updatedRoot);
        if (argumentIndex < 0)
        {
            return updatedDocument;
        }

        return await RemoveHoleAsync(
                updatedDocument,
                argumentIndex,
                fix.Template.Parameter.Name,
                cancellationToken)
            .ConfigureAwait(false);
    }

    private static FixCandidate? GetFixCandidate(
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

        // Moving text between #if and #endif would change which build contains it.
        if (invocation.ArgumentList.ContainsDirectives || invocation.ArgumentList.ContainsDiagnostics)
        {
            return null;
        }

        var argumentIndex = ArgumentIndexOfException(arguments, template.Value, exceptionArgument);
        if (!CanSafelyRewriteTemplate(
                root,
                model,
                template.Value.Expression,
                classifier.GetDialect(method),
                LoggingInvocationClassifier.IsNLogType(method.ContainingType),
                classifier.IsZLogger(method),
                valueCount: arguments.FindAll(a =>
                    a.Ordinal > template.Value.Ordinal && PropertyArgumentMapper.IsTemplateValue(a.Parameter)).Count,
                argumentIndex,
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
            RewrittenInvocation.Bind(model, invocation, moved, cancellationToken) is not { } bound ||
            bound.ReplacesParamsArray(cancellationToken))
        {
            return null;
        }

        var boundKnown = KnownSymbols.Resolve(bound.Model.Compilation, cancellationToken);
        if (!IsMatchingExceptionOverload(
                method,
                bound.Method,
                templateParameterName,
                allowsPlainMessageOverload,
                new LoggingInvocationClassifier(boundKnown),
                boundKnown))
        {
            return null;
        }

        if (!KeepsOtherParameters(invocation, arguments, template.Value, exceptionArgument, bound, cancellationToken))
        {
            return null;
        }

        return new FixCandidate(invocation, method, template.Value, exceptionArgument, moved);
    }

    private static async Task<Document> RemoveHoleAsync(
        Document document,
        int argumentIndex,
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

        var holes = BoundHoles(MessageTemplateParser.Parse(map.Value, updatedClassifier.GetDialect(method)));
        if (argumentIndex >= holes.Length)
        {
            return document;
        }

        var hole = holes[argumentIndex];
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
        if (exceptionArgument.NameColon is { } nameColon)
        {
            AppendCommentTrivia(leading, nameColon.GetTrailingTrivia());
        }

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

    private static int ArgumentIndexOfException(
        List<BoundTemplateArgument> arguments,
        BoundTemplateArgument template,
        ArgumentSyntax exceptionArgument) =>
        PropertyArgumentMapper.IndexOfArgument(arguments, template, exceptionArgument);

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
        out bool allowsPlainMessageOverload)
    {
        allowsPlainMessageOverload = false;
        var isOnlyValue = valueCount == 1;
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

        var hasAlignedHole = argumentIndex >= 0 && argumentIndex < holes.Length;
        if (hasAlignedHole)
        {
            if (!hasMap ||
                !map.AllowRewrite ||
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

        var exceptionRunsCode = RunsCode(exceptionArgument.Expression);
        for (var i = templateIndex; i < exceptionIndex; i++)
        {
            var argFlow = model.AnalyzeDataFlow(arguments[i].Expression);
            if (argFlow is null || !argFlow.Succeeded)
            {
                return true;
            }

            // Side effects make the order observable, as does reading a value that a call can change.
            var argumentRunsCode = RunsCode(arguments[i].Expression);
            if ((exceptionRunsCode && argumentRunsCode) ||
                (exceptionRunsCode &&
                 ReadsValueChangedBy(model, arguments[i].Expression, exceptionArgument.Expression)) ||
                (argumentRunsCode &&
                 ReadsValueChangedBy(model, exceptionArgument.Expression, arguments[i].Expression)))
            {
                return true;
            }

            if (AssignsMemberUsedBy(model, arguments[i].Expression, exceptionArgument.Expression) ||
                AssignsMemberUsedBy(model, exceptionArgument.Expression, arguments[i].Expression))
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

    // Data-flow analysis covers locals and parameters but not fields and properties.
    private static bool AssignsMemberUsedBy(SemanticModel model, ExpressionSyntax writer, ExpressionSyntax reader)
    {
        foreach (var node in writer.DescendantNodesAndSelf())
        {
            var target = node switch
            {
                AssignmentExpressionSyntax assignment => assignment.Left,
                ArgumentSyntax argument when !argument.RefKindKeyword.IsKind(SyntaxKind.None) => argument.Expression,
                PrefixUnaryExpressionSyntax prefix when prefix.IsKind(SyntaxKind.PreIncrementExpression) ||
                                                        prefix.IsKind(SyntaxKind.PreDecrementExpression) =>
                    prefix.Operand,
                PostfixUnaryExpressionSyntax postfix when postfix.IsKind(SyntaxKind.PostIncrementExpression) ||
                                                          postfix.IsKind(SyntaxKind.PostDecrementExpression) =>
                    postfix.Operand,
                _ => null
            };
            if (target is not null &&
                model.GetSymbolInfo(LiteralSpanMapper.Unwrap(target)).Symbol is
                    { Kind: SymbolKind.Field or SymbolKind.Property } member &&
                reader.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>().Any(name =>
                    name.Identifier.ValueText == member.Name &&
                    SymbolEqualityComparer.Default.Equals(model.GetSymbolInfo(name).Symbol, member)))
            {
                return true;
            }
        }

        return false;
    }

    private static bool ReadsValueChangedBy(
        SemanticModel model,
        ExpressionSyntax reader,
        ExpressionSyntax caller) =>
        ReadsMemberOfSharedValue(model, reader, caller) ||
        ReadsStateChangedBy(model, reader, caller) ||
        ReadsLocalUsedByNestedFunction(model, reader, caller);

    // `count` and `pending.Count` can change when unknown code runs first. Only calls into other libraries that
    // cannot reach the state of this project are known to leave it alone.
    private static bool ReadsStateChangedBy(
        SemanticModel model,
        ExpressionSyntax reader,
        ExpressionSyntax caller)
    {
        var readsMember = ReadsMember(reader);
        foreach (var name in reader.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>())
        {
            var state = model.GetSymbolInfo(name).Symbol;
            var isMutable = state is IFieldSymbol { IsReadOnly: false, IsConst: false }
                or IPropertySymbol { SetMethod: not null };
            if (!isMutable && state is not IPropertySymbol &&
                !(readsMember && state is IFieldSymbol { IsConst: false }))
            {
                continue;
            }

            var isShared = IsDeclaredHere(model, state!) && !StartsWithLocal(model, name);
            foreach (var call in caller.DescendantNodesAndSelf().Where(IsCall))
            {
                var called = model.GetSymbolInfo(call).Symbol;
                if (RunsDelegate(model, call) ? isShared || isMutable : isShared && CanReachThisProject(model, call))
                {
                    return true;
                }

                for (var type = call is InvocationExpressionSyntax ? called?.ContainingType : null;
                     type is not null;
                     type = type.BaseType)
                {
                    if (SymbolEqualityComparer.Default.Equals(type.OriginalDefinition,
                            state!.ContainingType?.OriginalDefinition))
                    {
                        return true;
                    }
                }
            }
        }

        return false;
    }

    private static bool CanReachThisProject(SemanticModel model, SyntaxNode call) =>
        model.GetSymbolInfo(call).Symbol is not { } called ||
        IsDeclaredHere(model, called) ||
        (call is InvocationExpressionSyntax invocation &&
         !StartsWithLocal(model, invocation.Expression) &&
         model.GetSymbolInfo(FirstPart(invocation.Expression)).Symbol is not INamespaceOrTypeSymbol);

    private static bool IsDeclaredHere(SemanticModel model, ISymbol symbol) =>
        SymbolEqualityComparer.Default.Equals(symbol.ContainingAssembly, model.Compilation.Assembly);

    private static bool RunsDelegate(SemanticModel model, SyntaxNode call)
    {
        var arguments = call switch
        {
            InvocationExpressionSyntax invocation => invocation.ArgumentList,
            BaseObjectCreationExpressionSyntax creation => creation.ArgumentList,
            _ => null
        };
        return model.GetSymbolInfo(call).Symbol is IMethodSymbol { MethodKind: MethodKind.DelegateInvoke } ||
               arguments?.Arguments.Any(argument =>
                   model.GetTypeInfo(argument.Expression).ConvertedType?.TypeKind == TypeKind.Delegate) == true;
    }

    private static bool StartsWithLocal(SemanticModel model, ExpressionSyntax expression) =>
        model.GetSymbolInfo(FirstPart(expression)).Symbol is ILocalSymbol or IParameterSymbol { IsThis: false };

    // The `order` of `order.Customer.Name`, given either the whole expression or one of its names.
    private static ExpressionSyntax FirstPart(ExpressionSyntax expression)
    {
        while (true)
        {
            var previous = expression switch
            {
                MemberAccessExpressionSyntax member => member.Expression,
                ElementAccessExpressionSyntax element => element.Expression,
                InvocationExpressionSyntax invocation => invocation.Expression,
                _ when expression.Parent is MemberAccessExpressionSyntax member && member.Name == expression =>
                    member.Expression,
                _ when expression is MemberBindingExpressionSyntax or ElementBindingExpressionSyntax ||
                       expression.Parent is MemberBindingExpressionSyntax =>
                    expression.Ancestors().OfType<ConditionalAccessExpressionSyntax>()
                        .First(access => !access.Expression.Contains(expression)).Expression,
                _ => LiteralSpanMapper.Unwrap(expression)
            };
            if (previous == expression)
            {
                return expression;
            }

            expression = previous;
        }
    }

    // `last` can change when a lambda or local function that assigns it runs first, and so can `queue.Count`
    // when one uses `queue`.
    private static bool ReadsLocalUsedByNestedFunction(
        SemanticModel model,
        ExpressionSyntax reader,
        ExpressionSyntax caller)
    {
        if (!caller.DescendantNodesAndSelf().Where(IsCall).Any(call =>
                RunsDelegate(model, call) ||
                model.GetSymbolInfo(call).Symbol is IMethodSymbol { MethodKind: MethodKind.LocalFunction }))
        {
            return false;
        }

        var locals = new HashSet<ISymbol>(SymbolEqualityComparer.Default);
        foreach (var name in reader.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>())
        {
            if (model.GetSymbolInfo(name).Symbol is { Kind: SymbolKind.Local or SymbolKind.Parameter } local)
            {
                locals.Add(local);
            }
        }

        if (locals.Count == 0)
        {
            return false;
        }

        var readsMember = ReadsMember(reader);
        SyntaxNode? member = reader.FirstAncestorOrSelf<MemberDeclarationSyntax>();
        foreach (var node in (member is GlobalStatementSyntax ? member.Parent! : member)?.DescendantNodes() ?? [])
        {
            var flow = node switch
            {
                AnonymousFunctionExpressionSyntax lambda => model.AnalyzeDataFlow(lambda),
                LocalFunctionStatementSyntax { Body: { } body } => model.AnalyzeDataFlow(body),
                LocalFunctionStatementSyntax { ExpressionBody.Expression: { } body } => model.AnalyzeDataFlow(body),
                _ => null
            };
            // The function around the logging call declares some of the locals itself.
            if (flow is not null &&
                (!flow.Succeeded ||
                 locals.Except(flow.VariablesDeclared, SymbolEqualityComparer.Default).Any(local =>
                     flow.WrittenInside.Contains(local!, SymbolEqualityComparer.Default) ||
                     (readsMember && flow.ReadInside.Contains(local!, SymbolEqualityComparer.Default)))))
            {
                return true;
            }
        }

        return false;
    }

    private static bool ReadsMember(ExpressionSyntax reader) =>
        reader.DescendantNodesAndSelf().Any(node => node is MemberAccessExpressionSyntax
            or ElementAccessExpressionSyntax or ConditionalAccessExpressionSyntax);

    // `errors.Count` can change when `errors.Dequeue()` runs first.
    private static bool ReadsMemberOfSharedValue(
        SemanticModel model,
        ExpressionSyntax reader,
        ExpressionSyntax caller)
    {
        if (!ReadsMember(reader))
        {
            return false;
        }

        foreach (var name in reader.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>())
        {
            if (model.GetSymbolInfo(name).Symbol is
                {
                    Kind: SymbolKind.Local or SymbolKind.Parameter or SymbolKind.Field or SymbolKind.Property
                } value &&
                caller.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>().Any(other =>
                    other.Identifier.ValueText == value.Name &&
                    SymbolEqualityComparer.Default.Equals(model.GetSymbolInfo(other).Symbol, value)))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsCall(SyntaxNode node) =>
        node is BaseObjectCreationExpressionSyntax or AwaitExpressionSyntax or InvocationExpressionSyntax
        {
            Expression: not IdentifierNameSyntax { Identifier.ValueText: "nameof" }
        };

    private static bool RunsCode(ExpressionSyntax expression)
    {
        foreach (var node in expression.DescendantNodesAndSelf(node => node is not AnonymousFunctionExpressionSyntax))
        {
            if (IsCall(node) || node is AssignmentExpressionSyntax ||
                node.IsKind(SyntaxKind.PreIncrementExpression) || node.IsKind(SyntaxKind.PostIncrementExpression) ||
                node.IsKind(SyntaxKind.PreDecrementExpression) || node.IsKind(SyntaxKind.PostDecrementExpression))
            {
                return true;
            }
        }

        return false;
    }

    // Without its exception, `Audit(string template, int eventId, params object[] values)` can become an overload
    // that has no `eventId` and logs it as the first value.
    private static bool KeepsOtherParameters(
        InvocationExpressionSyntax invocation,
        List<BoundTemplateArgument> arguments,
        BoundTemplateArgument template,
        ArgumentSyntax exceptionArgument,
        RewrittenInvocation bound,
        CancellationToken cancellationToken)
    {
        // The exception now takes the place of the template in the argument list.
        var movedTemplate =
            bound.Syntax.ArgumentList.Arguments[invocation.ArgumentList.Arguments.IndexOf(template.Argument) + 1];
        var movedArguments =
            TemplateArgumentResolver.MapArguments(bound.Model, bound.Syntax, bound.Method, cancellationToken);
        return OtherArguments(arguments.FindAll(argument => argument.Argument != exceptionArgument), template.Argument)
            .SequenceEqual(OtherArguments(movedArguments, movedTemplate));

        static IEnumerable<(string, string)> OtherArguments(
            List<BoundTemplateArgument> arguments, ArgumentSyntax template)
        {
            var ordinal = arguments.Find(argument => argument.Argument == template).Ordinal;
            return arguments.Where(argument =>
                    argument.Ordinal > ordinal && !PropertyArgumentMapper.IsTemplateValue(argument.Parameter))
                .Select(argument => (argument.Parameter.Name, argument.Expression.ToString()));
        }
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
        // The exception can itself be a call, so start from the argument that holds it.
        return root.FindNode(span, getInnermostNodeForTie: true)
            .FirstAncestorOrSelf<ArgumentSyntax>()?.Parent?.Parent as InvocationExpressionSyntax;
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
