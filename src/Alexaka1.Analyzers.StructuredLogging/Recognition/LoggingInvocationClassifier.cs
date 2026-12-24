using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

using Alexaka1.Analyzers.StructuredLogging.Parsing;

namespace Alexaka1.Analyzers.StructuredLogging.Recognition;

internal sealed class LoggingInvocationClassifier
{
    private const string MessageTemplateFormatMethodAttribute = "MessageTemplateFormatMethodAttribute";

    private readonly KnownSymbols _known;

    private readonly ConcurrentDictionary<IMethodSymbol, string?> _templateParameterNames =
        new(SymbolEqualityComparer.Default);

    private readonly ConcurrentDictionary<IMethodSymbol, bool> _supportsDestructuringOperator =
        new(SymbolEqualityComparer.Default);

    private readonly Func<IMethodSymbol, string?> _resolveTemplateParameterName;
    private readonly Func<IMethodSymbol, bool> _resolveSupportsDestructuringOperator;

    public LoggingInvocationClassifier(KnownSymbols known)
    {
        _known = known;
        _resolveTemplateParameterName = ResolveTemplateParameterName;
        _resolveSupportsDestructuringOperator = ResolveSupportsDestructuringOperator;
    }

    public string? GetTemplateParameterName(IMethodSymbol method)
    {
        if (_known.CoreLibrary is not null &&
            SymbolEqualityComparer.Default.Equals(method.ContainingAssembly, _known.CoreLibrary))
        {
            return null;
        }

        var original = method.OriginalDefinition;
        return _templateParameterNames.TryGetValue(original, out var cached)
            ? cached
            : _templateParameterNames.GetOrAdd(original, _resolveTemplateParameterName);
    }

    public TemplateDialect GetDialect(IMethodSymbol method) =>
        IsNLogType(method.ContainingType) || !SupportsDestructuringOperator(method)
            ? TemplateDialect.MicrosoftOrNLog
            : TemplateDialect.Serilog;

    public static bool IsNLogType(INamedTypeSymbol? type) =>
        type?.ContainingNamespace is { Name: "NLog", ContainingNamespace.IsGlobalNamespace: true };

    /// <summary>
    /// <c>logger.BeginScope($"...")</c> binds to <c>ILogger.BeginScope&lt;string&gt;</c> instead of the
    /// template extension, so the scope silently loses its structure.
    /// </summary>
    public bool IsStringScope(IMethodSymbol method) =>
        method is { Name: "BeginScope", TypeArguments: { Length: 1 } types } &&
        types[0].SpecialType == SpecialType.System_String &&
        (_known.Logger is not null
            ? SymbolEqualityComparer.Default.Equals(method.ContainingType, _known.Logger)
            : LoggerMessageParameterMapper.IsMicrosoftLoggingType(method.ContainingType, "ILogger"));

    /// <summary>
    /// Matches <c>LogContext.PushProperty(name, value)</c> and <c>ForContext(propertyName, value)</c>.
    /// </summary>
    public bool IsSerilogContextProperty(IMethodSymbol method) =>
        IsSerilogPushProperty(method) ||
        (method is { Name: "ForContext", TypeParameters.Length: 0, Parameters.Length: 3 } &&
         method.Parameters[0].Type.SpecialType == SpecialType.System_String &&
         // Other ILogger implementations can declare it differently, and the fix writes `destructureObjects: true`.
         method.Parameters[2] is { Name: "destructureObjects", Type.SpecialType: SpecialType.System_Boolean } &&
         IsSerilogLoggerOrLog(method.ContainingType));

    private static bool IsSerilogPushProperty(IMethodSymbol method)
    {
        if (method.Name != "PushProperty")
        {
            return false;
        }

        var containing = method.ContainingType;
        if (containing is null || containing.Name != "LogContext")
        {
            return false;
        }

        var contextNamespace = containing.ContainingNamespace;
        return contextNamespace.Name == "Context" &&
               contextNamespace.ContainingNamespace is
                   { Name: "Serilog", ContainingNamespace.IsGlobalNamespace: true };
    }

    public bool IsSerilogForContext(IMethodSymbol method)
    {
        if (method.Name != "ForContext" || method.TypeParameters.Length != 1 ||
            method.ContainingType is not { } containing)
        {
            return false;
        }

        return IsSerilogLoggerOrLog(containing);
    }

    private bool IsSerilogLoggerOrLog(INamedTypeSymbol containing)
    {
        // By name, because a project can declare its own `Serilog.Log` next to the real one.
        if (IsSerilogType(containing, "Log"))
        {
            return true;
        }

        if (_known.SerilogLogger is { } logger)
        {
            if (SymbolEqualityComparer.Default.Equals(containing, logger))
            {
                return true;
            }

            foreach (var implemented in containing.AllInterfaces)
            {
                if (SymbolEqualityComparer.Default.Equals(implemented, logger))
                {
                    return true;
                }
            }

            return false;
        }

        if (IsSerilogType(containing, "ILogger"))
        {
            return true;
        }

        foreach (var implemented in containing.AllInterfaces)
        {
            if (IsSerilogType(implemented, "ILogger"))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsSerilogType(INamedTypeSymbol type, string name) =>
        type.MetadataName == name && type.ContainingType is null &&
        type.ContainingNamespace is { Name: "Serilog", ContainingNamespace.IsGlobalNamespace: true };

    public bool IsGenericMicrosoftLogger(ITypeSymbol type, out ITypeSymbol? typeArgument)
    {
        typeArgument = null;
        if (type is not INamedTypeSymbol named || named.TypeArguments.Length != 1)
        {
            return false;
        }

        var isLogger = _known.GenericLogger is not null
            ? SymbolEqualityComparer.Default.Equals(named.OriginalDefinition, _known.GenericLogger)
            : LoggerMessageParameterMapper.IsMicrosoftLoggingType(named.OriginalDefinition, "ILogger`1");
        if (isLogger)
        {
            typeArgument = named.TypeArguments[0];
            return true;
        }

        return false;
    }

    public static IMethodSymbol? ResolveMethod(SemanticModel model, InvocationExpressionSyntax invocation,
        CancellationToken cancellationToken)
    {
        return ResolveMethod(model, invocation, cancellationToken, out _, out _);
    }

    public static IMethodSymbol? ResolveMethod(
        SemanticModel model,
        InvocationExpressionSyntax invocation,
        CancellationToken cancellationToken,
        out bool isCandidate,
        out ImmutableArray<ISymbol> candidateSymbols)
    {
        var info = model.GetSymbolInfo(invocation, cancellationToken);
        candidateSymbols = info.CandidateSymbols;
        if (info.Symbol is IMethodSymbol method)
        {
            isCandidate = false;
            return method;
        }

        foreach (var candidate in info.CandidateSymbols)
        {
            if (candidate is IMethodSymbol candidateMethod)
            {
                isCandidate = true;
                return candidateMethod;
            }
        }

        isCandidate = false;
        return null;
    }

    private string? ResolveTemplateParameterName(IMethodSymbol method)
    {
        for (var current = method; current is not null; current = current.OverriddenMethod)
        {
            foreach (var attribute in current.GetAttributes())
            {
                if (attribute.AttributeClass?.Name == MessageTemplateFormatMethodAttribute &&
                    attribute.ConstructorArguments.Length > 0 &&
                    attribute.ConstructorArguments[0].Value is string parameterName)
                {
                    // An override can name its parameters differently.
                    foreach (var parameter in current.Parameters)
                    {
                        if (parameter.Name == parameterName)
                        {
                            return method.Parameters[parameter.Ordinal].Name;
                        }
                    }

                    return parameterName;
                }
            }
        }

        // NLog does not annotate the overloads without values, nor some with a single value, mostly in NLog 4.
        // In the obsolete `Info(string message, Exception exception)` the exception is already in place.
        // NLog before 4.5 has no such attribute and formats values with string.Format, which fails on named holes.
        if (IsNLogType(method.ContainingType) &&
            method.ContainingType.Name is "Logger" or "ILogger" or "ILoggerBase" or "ILoggerExtensions"
                or "LogEventBuilder" &&
            method.Parameters.Length > 0 &&
            !LoggerMessageParameterMapper.IsException(method.Parameters[method.Parameters.Length - 1].Type, _known))
        {
            foreach (var parameter in method.Parameters)
            {
                if (parameter is { Name: "message", Type.SpecialType: SpecialType.System_String })
                {
                    return parameter.Ordinal == method.Parameters.Length - 1 ||
                           method.ContainingAssembly.GetTypeByMetadataName(
                               "NLog." + MessageTemplateFormatMethodAttribute) is not null
                        ? "message"
                        : null;
                }
            }
        }

        if (IsMicrosoftLoggerExtensions(method))
        {
            return method.Name == "BeginScope" ? "messageFormat" : "message";
        }

        if (LoggerMessageParameterMapper.IsLoggerMessageDefine(method, _known))
        {
            return "formatString";
        }

        if (IsZLogger(method))
        {
            var messageIsString = false;
            foreach (var parameter in method.Parameters)
            {
                if (parameter.Type.SpecialType != SpecialType.System_String)
                {
                    continue;
                }

                if (parameter.Name == "format")
                {
                    return parameter.Name;
                }

                messageIsString |= parameter.Name == "message";
            }

            return messageIsString ? "message" : null;
        }

        return null;
    }

    public bool SupportsDestructuringOperator(IMethodSymbol method)
    {
        var original = method.OriginalDefinition;
        return _supportsDestructuringOperator.TryGetValue(original, out var cached)
            ? cached
            : _supportsDestructuringOperator.GetOrAdd(original, _resolveSupportsDestructuringOperator);
    }

    private bool ResolveSupportsDestructuringOperator(IMethodSymbol method)
    {
        if (IsMicrosoftLoggerExtensions(method))
        {
            return false;
        }

        var containing = method.ContainingType;
        if (containing is null)
        {
            return true;
        }

        return !(_known.LoggerMessage is not null
            ? SymbolEqualityComparer.Default.Equals(containing, _known.LoggerMessage)
            : LoggerMessageParameterMapper.IsMicrosoftLoggingType(containing, "LoggerMessage"));
    }

    private bool IsMicrosoftLoggerExtensions(IMethodSymbol method)
    {
        var containing = method.ContainingType;
        if (containing is null)
        {
            return false;
        }

        return _known.LoggerExtensions is not null
            ? SymbolEqualityComparer.Default.Equals(containing, _known.LoggerExtensions)
            : LoggerMessageParameterMapper.IsMicrosoftLoggingType(containing, "LoggerExtensions");
    }

    public bool IsZLogger(IMethodSymbol method)
    {
        var containing = method.ContainingType;
        if (containing is null)
        {
            return false;
        }

        if (_known.ZLoggerExtensions is not null &&
            SymbolEqualityComparer.Default.Equals(containing, _known.ZLoggerExtensions))
        {
            return true;
        }

        if (IsZLoggerRootNamespace(containing.ContainingNamespace))
        {
            if (containing.ContainingType is null &&
                containing.MetadataName == "ZLoggerExtensions" &&
                containing.ContainingNamespace is { Name: "ZLogger", ContainingNamespace.IsGlobalNamespace: true })
            {
                return true;
            }

            if (method.Name.StartsWith("ZLog", StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsZLoggerRootNamespace(INamespaceSymbol? ns)
    {
        while (ns is not null && !ns.IsGlobalNamespace)
        {
            if (ns.ContainingNamespace is { IsGlobalNamespace: true })
            {
                return ns.Name == "ZLogger";
            }

            ns = ns.ContainingNamespace;
        }

        return false;
    }
}
