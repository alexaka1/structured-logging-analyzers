using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Alexaka1.Analyzers.StructuredLogging.Recognition;

internal sealed class UsingAliasCache
{
    private readonly Compilation _compilation;
    private ImmutableHashSet<string>? _globalAliases;
    private readonly ConcurrentDictionary<SyntaxTree, ImmutableHashSet<string>> _treeAliases = new();

    public UsingAliasCache(Compilation compilation)
    {
        _compilation = compilation;
    }

    public ImmutableHashSet<string> GetAliases(SyntaxTree tree, CancellationToken cancellationToken)
    {
        if (_treeAliases.TryGetValue(tree, out var cached))
        {
            return cached;
        }

        var globalAliases = GetGlobalAliases(cancellationToken);
        var computed = ComputeTreeAliases(tree, globalAliases, cancellationToken);
        return _treeAliases.GetOrAdd(tree, computed);
    }

    private ImmutableHashSet<string> GetGlobalAliases(CancellationToken cancellationToken)
    {
        var cached = Volatile.Read(ref _globalAliases);
        if (cached is not null)
        {
            return cached;
        }

        ImmutableHashSet<string>.Builder? globalBuilder = null;
        foreach (var tree in _compilation.SyntaxTrees)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (tree.GetRoot(cancellationToken) is not CompilationUnitSyntax root)
            {
                continue;
            }

            foreach (var usingDirective in root.Usings)
            {
                if (usingDirective.Alias is not null &&
                    usingDirective.GlobalKeyword.IsKind(SyntaxKind.GlobalKeyword))
                {
                    (globalBuilder ??= ImmutableHashSet.CreateBuilder<string>(StringComparer.Ordinal))
                        .Add(usingDirective.Alias.Name.Identifier.ValueText);
                }
            }
        }

        var computed = globalBuilder?.ToImmutable() ?? ImmutableHashSet<string>.Empty;
        return Interlocked.CompareExchange(ref _globalAliases, computed, null) ?? computed;
    }

    private static ImmutableHashSet<string> ComputeTreeAliases(
        SyntaxTree tree,
        ImmutableHashSet<string> globalAliases,
        CancellationToken cancellationToken)
    {
        if (tree.GetRoot(cancellationToken) is not CompilationUnitSyntax root)
        {
            return globalAliases;
        }

        ImmutableHashSet<string>.Builder? builder = null;
        CollectAliases(root.Usings, globalAliases, ref builder);
        CollectNamespaceAliases(root.Members, globalAliases, ref builder, cancellationToken);
        return builder is null ? globalAliases : builder.ToImmutable();
    }

    private static void CollectNamespaceAliases(
        SyntaxList<MemberDeclarationSyntax> members,
        ImmutableHashSet<string> globalAliases,
        ref ImmutableHashSet<string>.Builder? builder,
        CancellationToken cancellationToken)
    {
        for (var i = 0; i < members.Count; i++)
        {
            if (members[i] is BaseNamespaceDeclarationSyntax ns)
            {
                cancellationToken.ThrowIfCancellationRequested();
                CollectAliases(ns.Usings, globalAliases, ref builder);
                CollectNamespaceAliases(ns.Members, globalAliases, ref builder, cancellationToken);
            }
        }
    }

    private static void CollectAliases(
        SyntaxList<UsingDirectiveSyntax> usings,
        ImmutableHashSet<string> globalAliases,
        ref ImmutableHashSet<string>.Builder? builder)
    {
        for (var i = 0; i < usings.Count; i++)
        {
            var alias = usings[i].Alias;
            if (alias is null)
            {
                continue;
            }

            var name = alias.Name.Identifier.ValueText;
            if (globalAliases.Contains(name))
            {
                continue;
            }

            if (builder is null)
            {
                builder = globalAliases.ToBuilder();
            }

            builder.Add(name);
        }
    }
}

internal static class SyntaxFilters
{
    public static bool CouldBeGenericLoggerParameter(TypeSyntax type, ImmutableHashSet<string> aliases)
    {
        while (type is NullableTypeSyntax nullable)
        {
            type = nullable.ElementType;
        }

        switch (type)
        {
            case GenericNameSyntax generic:
                return generic.TypeArgumentList.Arguments.Count == 1 &&
                       generic.Identifier.ValueText == "ILogger";
            case QualifiedNameSyntax { Right: GenericNameSyntax generic }:
                return generic.TypeArgumentList.Arguments.Count == 1 &&
                       generic.Identifier.ValueText == "ILogger";
            case AliasQualifiedNameSyntax { Name: GenericNameSyntax generic }:
                return generic.TypeArgumentList.Arguments.Count == 1 &&
                       generic.Identifier.ValueText == "ILogger";
            case IdentifierNameSyntax identifier:
                return aliases.Count > 0 && aliases.Contains(identifier.Identifier.ValueText);
            default:
                return false;
        }
    }

    public static bool HasPotentialLoggerMessageAttribute(
        SyntaxList<AttributeListSyntax> attributeLists,
        ImmutableHashSet<string> aliases)
    {
        for (var i = 0; i < attributeLists.Count; i++)
        {
            var attributes = attributeLists[i].Attributes;
            for (var j = 0; j < attributes.Count; j++)
            {
                var nameSyntax = attributes[j].Name;
                SimpleNameSyntax? simpleName = nameSyntax switch
                {
                    SimpleNameSyntax simple => simple,
                    QualifiedNameSyntax qualified => qualified.Right,
                    AliasQualifiedNameSyntax aliasQualified => aliasQualified.Name,
                    _ => null
                };

                if (simpleName is not IdentifierNameSyntax identifier)
                {
                    continue;
                }

                var text = identifier.Identifier.ValueText;
                if (text is "LoggerMessage" or "LoggerMessageAttribute")
                {
                    return true;
                }

                if (nameSyntax is IdentifierNameSyntax &&
                    aliases.Count > 0 &&
                    (aliases.Contains(text) || aliases.Contains(text + "Attribute")))
                {
                    return true;
                }
            }
        }

        return false;
    }

    public static bool CouldBeLoggingInvocation(
        InvocationExpressionSyntax invocation,
        TypeArgumentListSyntax? typeArguments)
    {
        var invokedName = GetInvokedSimpleName(invocation);
        var arguments = invocation.ArgumentList.Arguments;
        if (arguments.Count == 0)
        {
            return typeArguments is { Arguments.Count: 1 } &&
                   invokedName?.Identifier.ValueText == "ForContext";
        }

        if (invokedName is not null)
        {
            var name = invokedName.Identifier.ValueText;
            if (name == "PushProperty" ||
                (name == "ForContext" && typeArguments is { Arguments.Count: 1 }))
            {
                return true;
            }
        }

        for (var i = 0; i < arguments.Count; i++)
        {
            if (!IsNonStringPrimitiveLiteral(arguments[i].Expression))
            {
                return true;
            }
        }

        return false;
    }

    public static bool IsSimpleLiteralThatCannotBeExceptionOrComplex(ExpressionSyntax expression)
    {
        while (expression is ParenthesizedExpressionSyntax parenthesized)
        {
            expression = parenthesized.Expression;
        }

        if (expression is PrefixUnaryExpressionSyntax unary)
        {
            expression = unary.Operand;
        }

        return expression is LiteralExpressionSyntax or InterpolatedStringExpressionSyntax;
    }

    public static bool IsNonNullSimpleLiteral(ExpressionSyntax expression)
    {
        while (expression is ParenthesizedExpressionSyntax parenthesized)
        {
            expression = parenthesized.Expression;
        }

        if (expression is PrefixUnaryExpressionSyntax unary)
        {
            expression = unary.Operand;
        }

        if (expression is InterpolatedStringExpressionSyntax)
        {
            return true;
        }

        return expression is LiteralExpressionSyntax literal &&
               !literal.IsKind(SyntaxKind.NullLiteralExpression) &&
               !literal.IsKind(SyntaxKind.DefaultLiteralExpression);
    }

    public static bool IsNonStringPrimitiveLiteral(ExpressionSyntax expression)
    {
        while (expression is ParenthesizedExpressionSyntax parenthesized)
        {
            expression = parenthesized.Expression;
        }

        if (expression is PrefixUnaryExpressionSyntax unary &&
            (unary.IsKind(SyntaxKind.UnaryMinusExpression) ||
             unary.IsKind(SyntaxKind.UnaryPlusExpression) ||
             unary.IsKind(SyntaxKind.BitwiseNotExpression) ||
             unary.IsKind(SyntaxKind.LogicalNotExpression)))
        {
            expression = unary.Operand;
        }

        return expression is LiteralExpressionSyntax literal &&
               literal.Kind() is SyntaxKind.NumericLiteralExpression
                   or SyntaxKind.TrueLiteralExpression
                   or SyntaxKind.FalseLiteralExpression
                   or SyntaxKind.CharacterLiteralExpression;
    }

    private static SimpleNameSyntax? GetInvokedSimpleName(InvocationExpressionSyntax invocation)
    {
        return invocation.Expression switch
        {
            SimpleNameSyntax simple => simple,
            MemberAccessExpressionSyntax member => member.Name,
            MemberBindingExpressionSyntax binding => binding.Name,
            _ => null
        };
    }
}
