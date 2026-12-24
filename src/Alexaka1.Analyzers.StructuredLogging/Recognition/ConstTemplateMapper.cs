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

    private string _value;
    private AttributeSyntax? _attributeSyntax;
    private ResolvedTemplateSource _resolved;
    private TemplateSourceMap? _map;
    private LoggerMessageParameters _parameters;
    private bool _hasResolvedSource;
    private bool _hasAllowRewrite;
    private bool _allowRewrite;
    private bool _classifiedParameters;

    public string Value => _value;

    private TemplateTarget(TemplateSourceMap map)
    {
        _value = map.Value;
        _map = map;
        _allowRewrite = true;
        _hasResolvedSource = true;
        _hasAllowRewrite = true;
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
        _value = value;
        _model = model;
        _attribute = attribute;
        _method = method;
        _known = known;
        _exclusivityCache = exclusivityCache;
        _identifierTokensByType = identifierTokensByType;
        _semanticModels = semanticModels;
    }

    public static TemplateTarget FromMap(TemplateSourceMap map) => new(map);

    public static TemplateTarget FromLoggerMessageAttribute(
        string? knownConstantValue,
        SemanticModel model,
        AttributeData attribute,
        IMethodSymbol method,
        KnownSymbols known,
        ConcurrentDictionary<ISymbol, bool> exclusivityCache,
        ConcurrentDictionary<INamedTypeSymbol,
            ImmutableDictionary<string, ImmutableArray<SyntaxToken>>> identifierTokensByType,
        ConcurrentDictionary<SyntaxTree, SemanticModel> semanticModels) =>
        new(
            knownConstantValue ?? string.Empty,
            model,
            attribute,
            method,
            known,
            exclusivityCache,
            identifierTokensByType,
            semanticModels);

    public bool TryGetMap(CancellationToken cancellationToken, out TemplateSourceMap map)
    {
        if (!_hasResolvedSource)
        {
            _hasResolvedSource = true;
            _attributeSyntax =
                (AttributeSyntax)_attribute!.ApplicationSyntaxReference!.GetSyntax(cancellationToken);
            if (LoggerMessageAttributeReader.FindMessageExpression(_attribute, _attributeSyntax) is
                { ContainsDiagnostics: false } expression)
            {
                _resolved = ConstTemplateMapper.Resolve(
                    _model!,
                    expression,
                    _method!,
                    _exclusivityCache!,
                    _identifierTokensByType!,
                    _semanticModels!,
                    cancellationToken);
                _map = _resolved.Map;
                if (_map is not null)
                {
                    _value = _map.Value;
                }
            }
        }

        map = _map!;
        return _map is not null;
    }

    public bool ResolveAllowRewrite(CancellationToken cancellationToken)
    {
        if (!_hasAllowRewrite)
        {
            _allowRewrite = TryGetMap(cancellationToken, out _) &&
                            _resolved.ResolveAllowRewrite(cancellationToken);
            _hasAllowRewrite = true;
        }

        return _allowRewrite;
    }

    public Location ResolveAttributeNameLocation(CancellationToken cancellationToken)
    {
        _attributeSyntax ??= (AttributeSyntax)_attribute!.ApplicationSyntaxReference!.GetSyntax(cancellationToken);
        return _attributeSyntax.Name.GetLocation();
    }

    public bool IsSpecialPlaceholder(string propertyName)
    {
        if (_method is null)
        {
            return false;
        }

        if (!_classifiedParameters)
        {
            _parameters = LoggerMessageParameterMapper.Classify(_method, _known!, includeTemplateParameters: false);
            _classifiedParameters = true;
        }

        return LoggerMessageParameterMapper.IsSpecialPlaceholder(_parameters, propertyName);
    }

    /// <summary>[LoggerMessage] holes bind to parameters by name, so a rename must keep matching the same one.</summary>
    public bool CanRename(string current, string suggested)
    {
        if (_method is null)
        {
            return true;
        }

        var parameters = LoggerMessageParameterMapper.Classify(_method, _known!);
        return !LoggerMessageParameterMapper.IsSpecialPlaceholder(parameters, suggested) &&
               LoggerMessageParameterMapper.FindByPlaceholder(parameters, suggested) is { } match &&
               (LoggerMessageParameterMapper.FindByPlaceholder(parameters, current) is not { } bound ||
                SymbolEqualityComparer.Default.Equals(bound, match));
    }

    public ImmutableArray<IParameterSymbol> GetLoggerMessageTemplateParameters() =>
        LoggerMessageParameterMapper.Classify(_method!, _known!).TemplateParameters;
}

internal readonly struct ResolvedTemplateSource
{
    private readonly SemanticModel? _model;
    private readonly ISymbol? _constSymbol;
    private readonly ConcurrentDictionary<ISymbol, bool>? _exclusivityCache;

    private readonly ConcurrentDictionary<INamedTypeSymbol,
        ImmutableDictionary<string, ImmutableArray<SyntaxToken>>>? _identifierTokensByType;

    private readonly ConcurrentDictionary<SyntaxTree, SemanticModel>? _semanticModels;
    private readonly bool _knownAllowRewrite;

    public ResolvedTemplateSource(TemplateSourceMap map, bool allowRewrite)
    {
        Map = map;
        _knownAllowRewrite = allowRewrite;
    }

    internal ResolvedTemplateSource(
        TemplateSourceMap map,
        SemanticModel model,
        ISymbol constSymbol,
        ConcurrentDictionary<ISymbol, bool> exclusivityCache,
        ConcurrentDictionary<INamedTypeSymbol,
            ImmutableDictionary<string, ImmutableArray<SyntaxToken>>> identifierTokensByType,
        ConcurrentDictionary<SyntaxTree, SemanticModel> semanticModels)
    {
        Map = map;
        _model = model;
        _constSymbol = constSymbol;
        _exclusivityCache = exclusivityCache;
        _identifierTokensByType = identifierTokensByType;
        _semanticModels = semanticModels;
    }

    public TemplateSourceMap? Map { get; }

    public bool ResolveAllowRewrite(CancellationToken cancellationToken)
    {
        if (_constSymbol is null)
        {
            return _knownAllowRewrite;
        }

        return ConstTemplateMapper.ResolveExclusivity(
            _model!,
            _constSymbol,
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
        ExpressionSyntax expression,
        ISymbol loggingMethod,
        ConcurrentDictionary<ISymbol, bool> exclusivityCache,
        ConcurrentDictionary<INamedTypeSymbol,
            ImmutableDictionary<string, ImmutableArray<SyntaxToken>>> identifierTokensByType,
        ConcurrentDictionary<SyntaxTree, SemanticModel> semanticModels,
        CancellationToken cancellationToken)
    {
        if (LiteralSpanMapper.TryMap(model, expression, cancellationToken, out var map))
        {
            return new ResolvedTemplateSource(map, allowRewrite: true);
        }

        if (!TryGetConstLiteral(model, expression, cancellationToken, out var constSymbol, out var literal) ||
            !ReferenceEquals(literal.SyntaxTree, expression.SyntaxTree) ||
            !LiteralSpanMapper.TryMap(model, literal, cancellationToken, out var constMap))
        {
            return ResolveUnmappedConstant(model, expression, cancellationToken);
        }

        if (!SymbolEqualityComparer.Default.Equals(constSymbol.ContainingType, loggingMethod.ContainingType) ||
            constSymbol.DeclaredAccessibility != Accessibility.Private)
        {
            return new ResolvedTemplateSource(constMap, allowRewrite: false);
        }

        return new ResolvedTemplateSource(
            constMap,
            model,
            constSymbol,
            exclusivityCache,
            identifierTokensByType,
            semanticModels);
    }

    internal static bool ResolveExclusivity(
        SemanticModel model,
        ISymbol constSymbol,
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
            return default;
        }

        var map = new TemplateSourceMap(text, Array.Empty<MappedChar>(), expression, allowRewrite: false);
        return new ResolvedTemplateSource(map, allowRewrite: false);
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
        expression = LiteralSpanMapper.Unwrap(expression);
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
        ConcurrentDictionary<INamedTypeSymbol,
            ImmutableDictionary<string, ImmutableArray<SyntaxToken>>> identifierTokensByType,
        ConcurrentDictionary<SyntaxTree, SemanticModel> semanticModels,
        CancellationToken cancellationToken)
    {
        var identifiers = identifierTokensByType.GetOrAdd(
            constSymbol.ContainingType,
            type => IndexIdentifierTokens(type, cancellationToken));
        if (!identifiers.TryGetValue(constSymbol.Name, out var candidates))
        {
            return false;
        }

        var candidateCount = 0;
        foreach (var token in candidates)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (token.Parent is not VariableDeclaratorSyntax)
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
            if (token.Parent is not IdentifierNameSyntax identifier)
            {
                continue;
            }

            var model = GetModel(callerModel, identifier.SyntaxTree, semanticModels);
            var symbol = model.GetSymbolInfo(identifier, cancellationToken).Symbol;
            // `Messages<int>.Message` is a constructed symbol of the same constant.
            if (!SymbolEqualityComparer.Default.Equals(symbol?.OriginalDefinition, constSymbol))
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

    internal static SemanticModel GetModel(
        SemanticModel callerModel,
        SyntaxTree tree,
        ConcurrentDictionary<SyntaxTree, SemanticModel> semanticModels) =>
        ReferenceEquals(tree, callerModel.SyntaxTree)
            ? callerModel
            : semanticModels.GetOrAdd(tree, t => callerModel.Compilation.GetSemanticModel(t));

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
}
