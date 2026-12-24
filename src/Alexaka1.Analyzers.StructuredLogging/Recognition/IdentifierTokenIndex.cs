using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Alexaka1.Analyzers.StructuredLogging.Recognition;

/// <summary>The identifier tokens in all declarations of one type, by name.</summary>
internal sealed class IdentifierTokenIndex
{
    private readonly object _gate = new();
    private Dictionary<string, List<SyntaxToken>>? _tokensByName;

    /// <remarks>
    /// A lock instead of <see cref="Lazy{T}"/>, which would cache the cancellation of the first caller.
    /// After a cancelled build, the next caller builds with its own token.
    /// </remarks>
    public Dictionary<string, List<SyntaxToken>> GetTokens(INamedTypeSymbol type, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            return _tokensByName ??= Build(type, cancellationToken);
        }
    }

    private static Dictionary<string, List<SyntaxToken>> Build(
        INamedTypeSymbol type,
        CancellationToken cancellationToken)
    {
        var tokensByName = new Dictionary<string, List<SyntaxToken>>(StringComparer.Ordinal);
        foreach (var syntaxRef in type.DeclaringSyntaxReferences)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var root = syntaxRef.GetSyntax(cancellationToken);
            foreach (var token in root.DescendantTokens())
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!token.IsKind(SyntaxKind.IdentifierToken))
                {
                    continue;
                }

                if (!tokensByName.TryGetValue(token.ValueText, out var tokens))
                {
                    tokens = new List<SyntaxToken>();
                    tokensByName.Add(token.ValueText, tokens);
                }

                tokens.Add(token);
            }
        }

        return tokensByName;
    }
}
