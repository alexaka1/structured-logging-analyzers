using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Alexaka1.Analyzers.StructuredLogging.Recognition;

internal sealed class UsingAliasCache
{
    private readonly Compilation _compilation;
    private readonly object _globalAliasesLock = new();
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

        lock (_globalAliasesLock)
        {
            cached = Volatile.Read(ref _globalAliases);
            if (cached is not null)
            {
                return cached;
            }

            ImmutableHashSet<string>.Builder? globalBuilder = null;
            foreach (var tree in _compilation.SyntaxTrees)
            {
                cancellationToken.ThrowIfCancellationRequested();
                foreach (var usingDirective in tree.GetCompilationUnitRoot(cancellationToken).Usings)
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
            Volatile.Write(ref _globalAliases, computed);
            return computed;
        }
    }

    private static ImmutableHashSet<string> ComputeTreeAliases(
        SyntaxTree tree,
        ImmutableHashSet<string> globalAliases,
        CancellationToken cancellationToken)
    {
        var root = tree.GetCompilationUnitRoot(cancellationToken);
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
    public static bool CouldBeGenericLoggerParameter(
        TypeSyntax type,
        UsingAliasCache usingAliases,
        CancellationToken cancellationToken)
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
                return usingAliases.GetAliases(type.SyntaxTree, cancellationToken)
                    .Contains(identifier.Identifier.ValueText);
            default:
                return false;
        }
    }

    public static bool HasPotentialLoggerMessageAttribute(
        SyntaxList<AttributeListSyntax> attributeLists,
        UsingAliasCache usingAliases,
        CancellationToken cancellationToken)
    {
        for (var i = 0; i < attributeLists.Count; i++)
        {
            var attributes = attributeLists[i].Attributes;
            for (var j = 0; j < attributes.Count; j++)
            {
                var nameSyntax = attributes[j].Name;
                if (GetRightmostName(nameSyntax) is not IdentifierNameSyntax identifier)
                {
                    continue;
                }

                var text = identifier.Identifier.ValueText;
                if (text is "LoggerMessage" or "LoggerMessageAttribute")
                {
                    return true;
                }

                if (nameSyntax is not IdentifierNameSyntax)
                {
                    continue;
                }

                var aliases = usingAliases.GetAliases(nameSyntax.SyntaxTree, cancellationToken);
                if (aliases.Count > 0 && (aliases.Contains(text) || aliases.Contains(text + "Attribute")))
                {
                    return true;
                }
            }
        }

        return false;
    }

    public static bool CouldCreateType(
        BaseObjectCreationExpressionSyntax creation,
        string typeName,
        UsingAliasCache usingAliases,
        CancellationToken cancellationToken)
    {
        if (creation is not ObjectCreationExpressionSyntax { Type: var type } ||
            GetRightmostName(type) is not { Identifier.ValueText: var name } ||
            name == typeName)
        {
            return true;
        }

        // `nint` and `nuint` are identifiers in syntax, but their symbols are named `IntPtr` and `UIntPtr`.
        return type is IdentifierNameSyntax &&
               (name is "nint" or "nuint" ||
                usingAliases.GetAliases(type.SyntaxTree, cancellationToken).Contains(name));
    }

    private static SimpleNameSyntax? GetRightmostName(TypeSyntax type) => type switch
    {
        SimpleNameSyntax simple => simple,
        QualifiedNameSyntax qualified => qualified.Right,
        AliasQualifiedNameSyntax aliasQualified => aliasQualified.Name,
        _ => null
    };

    public static bool CouldBeLoggingInvocation(InvocationExpressionSyntax invocation) =>
        invocation.ArgumentList.Arguments.Count > 0 ||
        GetTypeArgumentList(invocation) is
        {
            Arguments.Count: 1, Parent: GenericNameSyntax { Identifier.ValueText: "ForContext" }
        };

    public static TypeArgumentListSyntax? GetTypeArgumentList(InvocationExpressionSyntax invocation)
    {
        switch (invocation.Expression)
        {
            case GenericNameSyntax generic:
                return generic.TypeArgumentList;
            case MemberAccessExpressionSyntax { Name: GenericNameSyntax genericName }:
                return genericName.TypeArgumentList;
            case MemberBindingExpressionSyntax { Name: GenericNameSyntax genericName }:
                return genericName.TypeArgumentList;
            default:
                return null;
        }
    }

    public static bool IsSimpleLiteralThatCannotBeExceptionOrComplex(ExpressionSyntax expression) =>
        IsSafeSimpleLiteral(expression, allowNull: true);

    public static bool IsNonNullSimpleLiteral(ExpressionSyntax expression) =>
        IsSafeSimpleLiteral(expression, allowNull: false);

    private static bool IsSafeSimpleLiteral(ExpressionSyntax expression, bool allowNull)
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

        // Target-typed `default` can take an Exception or complex class type from the bound overload.
        return expression is LiteralExpressionSyntax literal &&
               !literal.IsKind(SyntaxKind.DefaultLiteralExpression) &&
               (allowNull || !literal.IsKind(SyntaxKind.NullLiteralExpression));
    }
}
