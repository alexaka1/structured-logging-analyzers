using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

using Alexaka1.Analyzers.StructuredLogging.Recognition;

namespace Alexaka1.Analyzers.StructuredLogging.CodeFixes;

/// <summary>
/// A rewritten invocation bound in an updated copy of its tree. Speculative binding is not enough: Roslyn
/// throws for <c>.Method(...)</c> without its <c>receiver?</c>.
/// </summary>
internal readonly struct RewrittenInvocation
{
    private RewrittenInvocation(
        SemanticModel model,
        InvocationExpressionSyntax syntax,
        IMethodSymbol method,
        KnownSymbols known,
        LoggingInvocationClassifier classifier,
        bool hasErrors)
    {
        Model = model;
        Syntax = syntax;
        Method = method;
        Known = known;
        Classifier = classifier;
        HasErrors = hasErrors;
    }

    public SemanticModel Model { get; }

    public InvocationExpressionSyntax Syntax { get; }

    public IMethodSymbol Method { get; }

    public KnownSymbols Known { get; }

    public LoggingInvocationClassifier Classifier { get; }

    /// <summary>True when the member around the call has errors, even if they are not new.</summary>
    public bool HasErrors { get; }

    public static RewrittenInvocation? Bind(
        SemanticModel model,
        InvocationRewrite rewrite,
        CancellationToken cancellationToken) =>
        BindAll(model, [rewrite], cancellationToken).TryGetValue(rewrite, out var bound) ? bound : null;

    /// <summary>
    /// Binds the rewrites in one updated tree and leaves out those that do not bind. They must be in document order
    /// and must not overlap.
    /// </summary>
    public static Dictionary<InvocationRewrite, RewrittenInvocation> BindAll(
        SemanticModel model,
        List<InvocationRewrite> rewrites,
        CancellationToken cancellationToken)
    {
        var results = new Dictionary<InvocationRewrite, RewrittenInvocation>();
        if (rewrites.Count == 0)
        {
            return results;
        }

        // Parses the text again: `a < b, c > (d)` becomes a call to the generic method `a<b, c>`.
        var tree = model.SyntaxTree;
        var changes = rewrites.ConvertAll(rewrite =>
            new TextChange(rewrite.Original.FullSpan, rewrite.Rewritten.ToFullString()));
        var updatedTree = tree.WithChangedText(tree.GetText(cancellationToken).WithChanges(changes));
        var updatedRoot = updatedTree.GetRoot(cancellationToken);
        var syntaxes = new List<InvocationExpressionSyntax>(rewrites.Count);
        var offset = 0;
        for (var i = 0; i < rewrites.Count; i++)
        {
            var start = rewrites[i].Original.SpanStart + offset;
            offset += changes[i].NewText!.Length - changes[i].Span.Length;
            if (updatedRoot.FindToken(start).Parent?
                    .AncestorsAndSelf().OfType<InvocationExpressionSyntax>()
                    .FirstOrDefault(node => node.SpanStart == start &&
                                            SyntaxFactory.AreEquivalent(node, rewrites[i].Rewritten)) is { } syntax)
            {
                syntaxes.Add(syntax);
                continue;
            }

            if (rewrites.Count == 1)
            {
                return results;
            }

            // Text that parses differently, such as in a malformed raw string, can also break the calls after it.
            results = BindAll(model, rewrites.Where((_, index) => index != i).ToList(), cancellationToken);
            if (Bind(model, rewrites[i], cancellationToken) is { } alone)
            {
                results.Add(rewrites[i], alone);
            }

            return results;
        }

        var updatedModel = model.Compilation.ReplaceSyntaxTree(tree, updatedTree).GetSemanticModel(updatedTree);
        var known = KnownSymbols.Resolve(updatedModel.Compilation, cancellationToken);
        var classifier = new LoggingInvocationClassifier(known);
        var errorsBefore = new Dictionary<TextSpan, int>();
        var errorsAfter = new Dictionary<TextSpan, int>();
        for (var i = 0; i < rewrites.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var original = rewrites[i].Original;
            var syntax = syntaxes[i];
            if (updatedModel.GetSymbolInfo(syntax, cancellationToken).Symbol is not IMethodSymbol method ||
                // A used result must keep its type: later code can depend on it.
                (original.Parent is not ExpressionStatementSyntax &&
                 method.ReturnType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) !=
                 model.GetTypeInfo(original, cancellationToken).Type?
                     .ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)))
            {
                continue;
            }

            var errors = CountErrors(updatedModel, syntax.FirstAncestorOrSelf<MemberDeclarationSyntax>(), errorsAfter,
                cancellationToken);
            if (errors <= CountErrors(model, rewrites[i].Member, errorsBefore, cancellationToken))
            {
                results.Add(rewrites[i],
                    new RewrittenInvocation(updatedModel, syntax, method, known, classifier, errors > 0));
            }
        }

        return results;
    }

    private static int CountErrors(
        SemanticModel model,
        MemberDeclarationSyntax? member,
        Dictionary<TextSpan, int> counts,
        CancellationToken cancellationToken)
    {
        var span = member?.Span ?? model.SyntaxTree.GetRoot(cancellationToken).FullSpan;
        if (!counts.TryGetValue(span, out var count))
        {
            count = model.GetDiagnostics(member?.Span, cancellationToken)
                .Count(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
            counts.Add(span, count);
        }

        return count;
    }

    /// <summary>
    /// True when the last value became the whole params array instead of its only element,
    /// as in <c>LogInformation("{Names}", names)</c> with a <c>string[]</c>, or a lone <c>null</c>.
    /// </summary>
    public bool ReplacesParamsArray(CancellationToken cancellationToken)
    {
        var parameters = Method.Parameters;
        var arguments = Syntax.ArgumentList.Arguments;
        if (parameters.Length == 0 ||
            !parameters[parameters.Length - 1].IsParams ||
            arguments.Count != parameters.Length)
        {
            return false;
        }

        var type = Model.GetTypeInfo(arguments[arguments.Count - 1].Expression, cancellationToken).Type;
        return type is null ||
               ((CSharpCompilation)Model.Compilation)
               .ClassifyConversion(type, parameters[parameters.Length - 1].Type).IsImplicit;
    }
}
