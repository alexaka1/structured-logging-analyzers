using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

using Alexaka1.Analyzers.StructuredLogging.Mapping;

namespace Alexaka1.Analyzers.StructuredLogging.Recognition;

internal struct TemplateTarget
{
    private readonly SemanticModel? _model;
    private readonly AttributeData? _attribute;
    private readonly IMethodSymbol? _method;
    private readonly KnownSymbols? _known;
    private readonly ConcurrentDictionary<ISymbol, bool>? _exclusivityCache;

    private readonly ConcurrentDictionary<INamedTypeSymbol,
        ImmutableDictionary<string, ImmutableArray<SyntaxToken>>>? _identifierTokensByType;

    private readonly ConcurrentDictionary<SyntaxTree, SemanticModel>? _semanticModels;

    private AttributeSyntax? _attributeSyntax;
    private ResolvedTemplateSource _resolved;
    private TemplateSourceMap? _map;
    private ExpressionSyntax? _expression;
    private LoggerMessageParameters _parameters;
    private bool _hasResolvedSource;
    private bool _hasTemplateSource;
    private bool _hasAllowRewrite;
    private bool _allowRewrite;
    private bool _classifiedParameters;

    public string Value { get; }

    private TemplateTarget(
        string value,
        TemplateSourceMap map,
        ExpressionSyntax? expression,
        bool allowRewrite)
    {
        Value = value;
        _map = map;
        _expression = expression;
        _allowRewrite = allowRewrite && map.AllowRewrite;
        _hasResolvedSource = true;
        _hasAllowRewrite = true;
    }

    private TemplateTarget(
        ResolvedTemplateSource resolved,
        AttributeSyntax attributeSyntax,
        IMethodSymbol method,
        KnownSymbols known)
    {
        Value = resolved.Map!.Value;
        _resolved = resolved;
        _map = resolved.Map;
        _expression = resolved.Expression;
        _attributeSyntax = attributeSyntax;
        _method = method;
        _known = known;
        _hasResolvedSource = true;
        _hasTemplateSource = true;
    }

    private TemplateTarget(
        string value,
        SemanticModel model,
        AttributeData attribute,
        IMethodSymbol method,
        KnownSymbols known,
        ConcurrentDictionary<ISymbol, bool> exclusivityCache,
        ConcurrentDictionary<INamedTypeSymbol,
            ImmutableDictionary<string, ImmutableArray<SyntaxToken>>> identifierTokensByType,
        ConcurrentDictionary<SyntaxTree, SemanticModel> semanticModels)
    {
        Value = value;
        _model = model;
        _attribute = attribute;
        _method = method;
        _known = known;
        _exclusivityCache = exclusivityCache;
        _identifierTokensByType = identifierTokensByType;
        _semanticModels = semanticModels;
    }

    public static TemplateTarget FromMap(TemplateSourceMap map, ExpressionSyntax? expression, bool allowRewrite) =>
        new(map.Value, map, expression, allowRewrite);

    public static TemplateTarget FromResolvedLoggerMessage(
        ResolvedTemplateSource resolved,
        AttributeSyntax attributeSyntax,
        IMethodSymbol method,
        KnownSymbols known) =>
        new(resolved, attributeSyntax, method, known);

    public static TemplateTarget FromLoggerMessageConstant(
        string value,
        SemanticModel model,
        AttributeData attribute,
        IMethodSymbol method,
        KnownSymbols known,
        ConcurrentDictionary<ISymbol, bool> exclusivityCache,
        ConcurrentDictionary<INamedTypeSymbol,
            ImmutableDictionary<string, ImmutableArray<SyntaxToken>>> identifierTokensByType,
        ConcurrentDictionary<SyntaxTree, SemanticModel> semanticModels) =>
        new(
            value,
            model,
            attribute,
            method,
            known,
            exclusivityCache,
            identifierTokensByType,
            semanticModels);

    public bool TryGetMap(
        CancellationToken cancellationToken,
        out TemplateSourceMap map,
        out ExpressionSyntax? expression)
    {
        if (!_hasResolvedSource)
        {
            _hasResolvedSource = true;
            if (_attribute is not null &&
                LoggerMessageAttributeReader.TryCreateTemplate(_attribute, cancellationToken, out var template))
            {
                _attributeSyntax = template.Attribute;
                if (template.Expression is null || !template.Expression.ContainsDiagnostics)
                {
                    _resolved = ConstTemplateMapper.Resolve(
                        _model!,
                        template.Expression,
                        _method!,
                        _exclusivityCache!,
                        _identifierTokensByType!,
                        _semanticModels!,
                        cancellationToken);
                    _hasTemplateSource = true;
                    _map = _resolved.Map;
                    _expression = _resolved.Expression;
                }
            }
        }

        map = _map!;
        expression = _expression;
        return _map is not null;
    }

    public bool ResolveAllowRewrite(CancellationToken cancellationToken)
    {
        if (!_hasAllowRewrite)
        {
            if (!TryGetMap(cancellationToken, out var map, out _))
            {
                _allowRewrite = false;
            }
            else if (_hasTemplateSource)
            {
                _allowRewrite = _resolved.ResolveAllowRewrite(cancellationToken) && map.AllowRewrite;
            }
            else
            {
                _allowRewrite = _allowRewrite && map.AllowRewrite;
            }

            _hasAllowRewrite = true;
        }

        return _allowRewrite;
    }

    public Location? ResolveAttributeNameLocation(CancellationToken cancellationToken)
    {
        if (_attributeSyntax is null && _attribute is not null)
        {
            _attributeSyntax = _attribute.ApplicationSyntaxReference?.GetSyntax(cancellationToken) as AttributeSyntax;
        }

        return _attributeSyntax?.Name.GetLocation();
    }

    public bool IsSpecialPlaceholder(string propertyName)
    {
        if (_known is null || _method is null)
        {
            return false;
        }

        if (!_classifiedParameters)
        {
            _parameters = LoggerMessageParameterMapper.Classify(_method, _known, includeTemplateParameters: false);
            _classifiedParameters = true;
        }

        return LoggerMessageParameterMapper.IsSpecialPlaceholder(_parameters, propertyName);
    }

    public ImmutableArray<IParameterSymbol>? GetLoggerMessageTemplateParameters()
    {
        if (_known is null || _method is null)
        {
            return null;
        }

        return LoggerMessageParameterMapper.Classify(_method, _known, includeTemplateParameters: true)
            .TemplateParameters;
    }
}

internal readonly struct ResolvedTemplateSource
{
    private readonly SemanticModel? _model;
    private readonly ISymbol? _constSymbol;
    private readonly ISymbol? _loggingMethod;
    private readonly ConcurrentDictionary<ISymbol, bool>? _exclusivityCache;

    private readonly ConcurrentDictionary<INamedTypeSymbol,
        ImmutableDictionary<string, ImmutableArray<SyntaxToken>>>? _identifierTokensByType;

    private readonly ConcurrentDictionary<SyntaxTree, SemanticModel>? _semanticModels;
    private readonly bool _knownAllowRewrite;

    public ResolvedTemplateSource(TemplateSourceMap? map, ExpressionSyntax? expression, bool allowRewrite)
    {
        Map = map;
        Expression = expression;
        _knownAllowRewrite = allowRewrite;
        _model = null;
        _constSymbol = null;
        _loggingMethod = null;
        _exclusivityCache = null;
        _identifierTokensByType = null;
        _semanticModels = null;
    }

    internal ResolvedTemplateSource(
        TemplateSourceMap map,
        ExpressionSyntax expression,
        SemanticModel model,
        ISymbol constSymbol,
        ISymbol loggingMethod,
        ConcurrentDictionary<ISymbol, bool> exclusivityCache,
        ConcurrentDictionary<INamedTypeSymbol,
            ImmutableDictionary<string, ImmutableArray<SyntaxToken>>> identifierTokensByType,
        ConcurrentDictionary<SyntaxTree, SemanticModel> semanticModels)
    {
        Map = map;
        Expression = expression;
        _knownAllowRewrite = false;
        _model = model;
        _constSymbol = constSymbol;
        _loggingMethod = loggingMethod;
        _exclusivityCache = exclusivityCache;
        _identifierTokensByType = identifierTokensByType;
        _semanticModels = semanticModels;
    }

    public TemplateSourceMap? Map { get; }

    public ExpressionSyntax? Expression { get; }

    public bool ResolveAllowRewrite(CancellationToken cancellationToken)
    {
        if (_constSymbol is null)
        {
            return _knownAllowRewrite;
        }

        return Map is not null &&
               Map.AllowRewrite &&
               ConstTemplateMapper.ResolveExclusivity(
                   _model!,
                   _constSymbol,
                   _loggingMethod!,
                   _exclusivityCache!,
                   _identifierTokensByType!,
                   _semanticModels!,
                   cancellationToken);
    }
}

internal static class ConstTemplateMapper
{
    public static ResolvedTemplateSource Resolve(
        SemanticModel model,
        ExpressionSyntax? expression,
        ISymbol loggingMethod,
        ConcurrentDictionary<ISymbol, bool> exclusivityCache,
        ConcurrentDictionary<INamedTypeSymbol,
            ImmutableDictionary<string, ImmutableArray<SyntaxToken>>> identifierTokensByType,
        ConcurrentDictionary<SyntaxTree, SemanticModel> semanticModels,
        CancellationToken cancellationToken)
    {
        if (expression is null)
        {
            return new ResolvedTemplateSource(null, null, allowRewrite: false);
        }

        if (LiteralSpanMapper.TryMap(model, expression, cancellationToken, out var map))
        {
            return new ResolvedTemplateSource(map, expression, map.AllowRewrite);
        }

        if (!TryGetConstLiteral(model, expression, cancellationToken, out var constSymbol, out var literal))
        {
            return ResolveUnmappedConstant(model, expression, cancellationToken);
        }

        if (!ReferenceEquals(literal.SyntaxTree, expression.SyntaxTree))
        {
            return ResolveUnmappedConstant(model, expression, cancellationToken);
        }

        if (!LiteralSpanMapper.TryMap(model, literal, cancellationToken, out var constMap))
        {
            return ResolveUnmappedConstant(model, expression, cancellationToken);
        }

        if (!constMap.AllowRewrite)
        {
            return new ResolvedTemplateSource(constMap, literal, allowRewrite: false);
        }

        var containingType = constSymbol.ContainingType;
        if (containingType is null ||
            !SymbolEqualityComparer.Default.Equals(containingType, loggingMethod.ContainingType))
        {
            return new ResolvedTemplateSource(constMap, literal, allowRewrite: false);
        }

        if (constSymbol.DeclaredAccessibility != Accessibility.Private)
        {
            return new ResolvedTemplateSource(constMap, literal, allowRewrite: false);
        }

        if (exclusivityCache.TryGetValue(constSymbol, out var exclusive))
        {
            return new ResolvedTemplateSource(constMap, literal, exclusive);
        }

        return new ResolvedTemplateSource(
            constMap,
            literal,
            model,
            constSymbol,
            loggingMethod,
            exclusivityCache,
            identifierTokensByType,
            semanticModels);
    }

    internal static bool ResolveExclusivity(
        SemanticModel model,
        ISymbol constSymbol,
        ISymbol loggingMethod,
        ConcurrentDictionary<ISymbol, bool> exclusivityCache,
        ConcurrentDictionary<INamedTypeSymbol,
            ImmutableDictionary<string, ImmutableArray<SyntaxToken>>> identifierTokensByType,
        ConcurrentDictionary<SyntaxTree, SemanticModel> semanticModels,
        CancellationToken cancellationToken)
    {
        if (!exclusivityCache.TryGetValue(constSymbol, out var exclusive))
        {
            exclusive = IsExclusiveToMethod(
                model,
                constSymbol,
                loggingMethod,
                identifierTokensByType,
                semanticModels,
                cancellationToken);
            exclusivityCache.TryAdd(constSymbol, exclusive);
        }

        return exclusive;
    }

    private static ResolvedTemplateSource ResolveUnmappedConstant(
        SemanticModel model,
        ExpressionSyntax expression,
        CancellationToken cancellationToken)
    {
        if (!LiteralSpanMapper.TryGetConstantText(model, expression, cancellationToken, out var text))
        {
            return new ResolvedTemplateSource(null, expression, allowRewrite: false);
        }

        var map = new TemplateSourceMap(text, Array.Empty<MappedChar>(), expression, allowRewrite: false);
        return new ResolvedTemplateSource(map, expression, allowRewrite: false);
    }

    private static bool TryGetConstLiteral(
        SemanticModel model,
        ExpressionSyntax expression,
        CancellationToken cancellationToken,
        out ISymbol constSymbol,
        out ExpressionSyntax literal)
    {
        constSymbol = null!;
        literal = null!;
        expression = Unwrap(expression);
        var symbol = model.GetSymbolInfo(expression, cancellationToken).Symbol;
        if (symbol is not IFieldSymbol field || !field.IsConst || field.Type.SpecialType != SpecialType.System_String)
        {
            return false;
        }

        foreach (var reference in field.DeclaringSyntaxReferences)
        {
            if (reference.GetSyntax(cancellationToken) is not VariableDeclaratorSyntax declarator ||
                declarator.Initializer?.Value is null)
            {
                continue;
            }

            constSymbol = field;
            literal = declarator.Initializer.Value;
            return true;
        }

        return false;
    }

    private static bool IsExclusiveToMethod(
        SemanticModel callerModel,
        ISymbol constSymbol,
        ISymbol loggingMethod,
        ConcurrentDictionary<INamedTypeSymbol,
            ImmutableDictionary<string, ImmutableArray<SyntaxToken>>> identifierTokensByType,
        ConcurrentDictionary<SyntaxTree, SemanticModel> semanticModels,
        CancellationToken cancellationToken)
    {
        var containingType = constSymbol.ContainingType;
        if (containingType is null ||
            !SymbolEqualityComparer.Default.Equals(containingType, loggingMethod.ContainingType))
        {
            return false;
        }

        var identifiers = identifierTokensByType.GetOrAdd(
            containingType,
            type => IndexIdentifierTokens(type, cancellationToken));
        if (!identifiers.TryGetValue(constSymbol.Name, out var candidates))
        {
            return false;
        }

        var candidateCount = 0;
        foreach (var token in candidates)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!IsDeclarationToken(token, constSymbol))
            {
                candidateCount++;
            }
        }

        if (candidateCount == 1)
        {
            return true;
        }

        var uses = 0;
        foreach (var token in candidates)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (IsDeclarationToken(token, constSymbol))
            {
                continue;
            }

            if (token.Parent is not IdentifierNameSyntax identifier)
            {
                continue;
            }

            var tree = identifier.SyntaxTree;
            var model = ReferenceEquals(tree, callerModel.SyntaxTree)
                ? callerModel
                : semanticModels.GetOrAdd(tree, t => callerModel.Compilation.GetSemanticModel(t));
            var symbol = model.GetSymbolInfo(identifier, cancellationToken).Symbol;
            if (!SymbolEqualityComparer.Default.Equals(symbol, constSymbol))
            {
                continue;
            }

            uses++;
            if (uses > 1)
            {
                return false;
            }
        }

        return uses == 1;
    }

    private static ImmutableDictionary<string, ImmutableArray<SyntaxToken>> IndexIdentifierTokens(
        INamedTypeSymbol containingType,
        CancellationToken cancellationToken)
    {
        var tokensByName = new Dictionary<string, List<SyntaxToken>>(StringComparer.Ordinal);
        foreach (var syntaxRef in containingType.DeclaringSyntaxReferences)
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

        var result = ImmutableDictionary.CreateBuilder<string, ImmutableArray<SyntaxToken>>(StringComparer.Ordinal);
        foreach (var pair in tokensByName)
        {
            result.Add(pair.Key, pair.Value.ToImmutableArray());
        }

        return result.ToImmutable();
    }

    private static bool IsDeclarationToken(SyntaxToken token, ISymbol constSymbol)
    {
        if (token.Parent is not VariableDeclaratorSyntax declarator)
        {
            return false;
        }

        foreach (var syntaxRef in constSymbol.DeclaringSyntaxReferences)
        {
            if (ReferenceEquals(syntaxRef.SyntaxTree, token.SyntaxTree) && syntaxRef.Span == declarator.Span)
            {
                return true;
            }
        }

        return false;
    }

    private static ExpressionSyntax Unwrap(ExpressionSyntax expression)
    {
        while (true)
        {
            switch (expression)
            {
                case ParenthesizedExpressionSyntax parenthesized:
                    expression = parenthesized.Expression;
                    continue;
                case CastExpressionSyntax cast:
                    expression = cast.Expression;
                    continue;
                default:
                    return expression;
            }
        }
    }
}
