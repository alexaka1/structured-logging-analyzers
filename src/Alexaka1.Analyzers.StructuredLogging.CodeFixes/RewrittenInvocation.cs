using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

using Alexaka1.Analyzers.StructuredLogging.Recognition;

namespace Alexaka1.Analyzers.StructuredLogging.CodeFixes;

/// <summary>A proposed rewrite of a logging call, and the check that the bound result means the same.</summary>
internal sealed class InvocationRewrite(
    InvocationExpressionSyntax original,
    InvocationExpressionSyntax rewritten,
    Func<RewrittenInvocation, CancellationToken, bool> isSafe)
{
    public InvocationExpressionSyntax Original { get; } = original;

    public InvocationExpressionSyntax Rewritten { get; } = rewritten;

    public Func<RewrittenInvocation, CancellationToken, bool> IsSafe { get; } = isSafe;
}

/// <summary>
/// A rewritten invocation bound in an updated copy of its tree. Speculative binding is not enough: Roslyn
/// throws for <c>.Method(...)</c> without its <c>receiver?</c>.
/// </summary>
internal readonly struct RewrittenInvocation
{
    private RewrittenInvocation(
        SemanticModel model,
        KnownSymbols known,
        InvocationExpressionSyntax syntax,
        IMethodSymbol method,
        bool hasErrors)
    {
        Model = model;
        Known = known;
        Syntax = syntax;
        Method = method;
        HasErrors = hasErrors;
    }

    public SemanticModel Model { get; }

    public KnownSymbols Known { get; }

    public InvocationExpressionSyntax Syntax { get; }

    public IMethodSymbol Method { get; }

    private bool HasErrors { get; }

    /// <summary>
    /// Finds the rewrites that are safe on their own. Binding the file once for each of them is slow, so this binds
    /// them together first.
    /// </summary>
    public static HashSet<InvocationRewrite> FindSafe(
        SemanticModel model,
        IReadOnlyCollection<InvocationRewrite> rewrites,
        CancellationToken cancellationToken)
    {
        var safe = new HashSet<InvocationRewrite>();
        var remaining = new HashSet<InvocationRewrite>(rewrites);
        if (rewrites.Count > 1)
        {
            // A logging call can contain another one.
            var batch = new List<InvocationRewrite>();
            foreach (var rewrite in rewrites.OrderBy(rewrite => rewrite.Original.SpanStart))
            {
                if (batch.Count == 0 ||
                    batch[batch.Count - 1].Original.FullSpan.End <= rewrite.Original.FullSpan.Start)
                {
                    batch.Add(rewrite);
                }
            }

            // Calls in one member can hide or cause each other's errors. Without errors, each gets the same answer
            // as on its own.
            foreach (var member in BindAll(model, batch, cancellationToken).GroupBy(pair => GetScope(pair.Key)))
            {
                if (member.All(pair => pair.Value is { HasErrors: false }))
                {
                    foreach (var pair in member)
                    {
                        Decide(pair.Key, pair.Value);
                    }
                }
            }
        }

        foreach (var rewrite in remaining.ToList())
        {
            Decide(rewrite, BindAll(model, [rewrite], cancellationToken)[rewrite]);
        }

        return safe;

        void Decide(InvocationRewrite rewrite, RewrittenInvocation? bound)
        {
            remaining.Remove(rewrite);
            if (bound is { } result && rewrite.IsSafe(result, cancellationToken))
            {
                safe.Add(rewrite);
            }
        }
    }

    private static SyntaxNode? GetScope(InvocationRewrite rewrite) =>
        rewrite.Original.FirstAncestorOrSelf<MemberDeclarationSyntax>() switch
        {
            // Top-level statements share their locals.
            GlobalStatementSyntax statement => statement.Parent,
            var member => member
        };

    // The rewrites must be in document order and must not overlap.
    private static Dictionary<InvocationRewrite, RewrittenInvocation?> BindAll(
        SemanticModel model,
        List<InvocationRewrite> rewrites,
        CancellationToken cancellationToken)
    {
        var results = rewrites.ToDictionary(rewrite => rewrite, _ => (RewrittenInvocation?)null);

        // Parses the text again: `a < b, c > (d)` becomes a call to the generic method `a<b, c>`.
        var tree = model.SyntaxTree;
        var changes = rewrites.ConvertAll(rewrite =>
            new TextChange(rewrite.Original.FullSpan, rewrite.Rewritten.ToFullString()));
        var updatedTree = tree.WithChangedText(tree.GetText(cancellationToken).WithChanges(changes));
        if (rewrites.Count > 1 && updatedTree.GetDiagnostics(cancellationToken)
                .Any(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error))
        {
            // After a syntax error, one rewrite can change how the parser reads another one.
            return results;
        }

        var updatedModel = model.Compilation.ReplaceSyntaxTree(tree, updatedTree).GetSemanticModel(updatedTree);
        var known = KnownSymbols.Resolve(updatedModel.Compilation, cancellationToken);
        var errorsBefore = new Dictionary<TextSpan, int>();
        var errorsAfter = new Dictionary<TextSpan, int>();
        var offset = 0;
        for (var i = 0; i < rewrites.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var original = rewrites[i].Original;
            var start = original.SpanStart + offset;
            offset += changes[i].NewText!.Length - changes[i].Span.Length;
            var syntax = updatedTree.GetRoot(cancellationToken).FindToken(start).Parent?
                .AncestorsAndSelf().OfType<InvocationExpressionSyntax>()
                .FirstOrDefault(node => node.SpanStart == start &&
                                        SyntaxFactory.AreEquivalent(node, rewrites[i].Rewritten));
            if (syntax is not null &&
                updatedModel.GetSymbolInfo(syntax, cancellationToken).Symbol is IMethodSymbol method &&
                // A used result must keep its type: later code can depend on it.
                (original.Parent is ExpressionStatementSyntax ||
                 method.ReturnType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) ==
                 model.GetTypeInfo(original, cancellationToken).Type?
                     .ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)))
            {
                var errors = CountErrors(updatedModel, syntax, errorsAfter, cancellationToken);
                if (errors <= CountErrors(model, original, errorsBefore, cancellationToken))
                {
                    results[rewrites[i]] = new RewrittenInvocation(updatedModel, known, syntax, method, errors > 0);
                }
            }
        }

        return results;
    }

    private static int CountErrors(
        SemanticModel model,
        InvocationExpressionSyntax invocation,
        Dictionary<TextSpan, int> counts,
        CancellationToken cancellationToken)
    {
        var span = invocation.FirstAncestorOrSelf<MemberDeclarationSyntax>()?.Span;
        if (!counts.TryGetValue(span ?? default, out var count))
        {
            count = model.GetDiagnostics(span, cancellationToken)
                .Count(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
            counts.Add(span ?? default, count);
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
