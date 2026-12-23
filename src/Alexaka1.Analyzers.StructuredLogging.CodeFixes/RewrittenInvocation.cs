using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Alexaka1.Analyzers.StructuredLogging.CodeFixes;

/// <summary>
/// A rewritten invocation bound in an updated copy of its tree. Speculative binding is not enough: Roslyn
/// throws for <c>.Method(...)</c> without its <c>receiver?</c>.
/// </summary>
internal readonly struct RewrittenInvocation
{
    private RewrittenInvocation(SemanticModel model, InvocationExpressionSyntax syntax, IMethodSymbol method)
    {
        Model = model;
        Syntax = syntax;
        Method = method;
    }

    public SemanticModel Model { get; }

    public InvocationExpressionSyntax Syntax { get; }

    public IMethodSymbol Method { get; }

    public static RewrittenInvocation? Bind(
        SemanticModel model,
        InvocationExpressionSyntax original,
        InvocationExpressionSyntax rewritten,
        CancellationToken cancellationToken)
    {
        var annotation = new SyntaxAnnotation();
        var tree = original.SyntaxTree;
        var updatedTree = tree.WithRootAndOptions(
            tree.GetRoot(cancellationToken).ReplaceNode(original, rewritten.WithAdditionalAnnotations(annotation)),
            tree.Options);
        var updatedModel = model.Compilation.ReplaceSyntaxTree(tree, updatedTree).GetSemanticModel(updatedTree);
        foreach (var node in updatedTree.GetRoot(cancellationToken).GetAnnotatedNodes(annotation))
        {
            if (node is InvocationExpressionSyntax syntax &&
                updatedModel.GetSymbolInfo(syntax, cancellationToken).Symbol is IMethodSymbol method &&
                (original.Parent is ExpressionStatementSyntax ||
                 updatedModel.GetTypeInfo(syntax, cancellationToken).Type?.ToDisplayString() ==
                 model.GetTypeInfo(original, cancellationToken).Type?.ToDisplayString()))
            {
                return new RewrittenInvocation(updatedModel, syntax, method);
            }
        }

        return null;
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
