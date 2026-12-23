using Microsoft.CodeAnalysis;

namespace Alexaka1.Analyzers.StructuredLogging.Recognition;

internal readonly struct LoggerMessageParameters
{
    public LoggerMessageParameters(
        IParameterSymbol? logger,
        IParameterSymbol? logLevel,
        IParameterSymbol? exception,
        ImmutableArray<IParameterSymbol> templateParameters)
    {
        Logger = logger;
        LogLevel = logLevel;
        Exception = exception;
        TemplateParameters = templateParameters;
    }

    public IParameterSymbol? Logger { get; }

    public IParameterSymbol? LogLevel { get; }

    public IParameterSymbol? Exception { get; }

    public ImmutableArray<IParameterSymbol> TemplateParameters { get; }
}

internal static class LoggerMessageParameterMapper
{
    public static LoggerMessageParameters Classify(
        IMethodSymbol method,
        KnownSymbols known,
        bool includeTemplateParameters = true)
    {
        IParameterSymbol? logger = null;
        IParameterSymbol? logLevel = null;
        IParameterSymbol? exception = null;
        ImmutableArray<IParameterSymbol>.Builder? template = includeTemplateParameters
            ? ImmutableArray.CreateBuilder<IParameterSymbol>(method.Parameters.Length)
            : null;

        foreach (var parameter in method.Parameters)
        {
            if (logger is null && IsLogger(parameter.Type, known))
            {
                logger = parameter;
                continue;
            }

            if (logLevel is null && IsLogLevel(parameter.Type, known))
            {
                logLevel = parameter;
                continue;
            }

            if (exception is null && IsException(parameter.Type, known))
            {
                exception = parameter;
                continue;
            }

            template?.Add(parameter);
        }

        return new LoggerMessageParameters(
            logger,
            logLevel,
            exception,
            template?.ToImmutable() ?? ImmutableArray<IParameterSymbol>.Empty);
    }

    public static IParameterSymbol? FindByPlaceholder(LoggerMessageParameters parameters, string propertyName)
    {
        IParameterSymbol? match = null;
        foreach (var parameter in parameters.TemplateParameters)
        {
            if (!NamesMatch(parameter.Name, propertyName))
            {
                continue;
            }

            if (match is not null)
            {
                return null;
            }

            match = parameter;
        }

        return match;
    }

    public static bool IsSpecialPlaceholder(LoggerMessageParameters parameters, string propertyName)
    {
        return Matches(parameters.Logger, propertyName) ||
               Matches(parameters.LogLevel, propertyName) ||
               Matches(parameters.Exception, propertyName);
    }

    public static bool NamesMatch(string left, string right)
    {
        return string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsLogger(ITypeSymbol type, KnownSymbols known)
    {
        if (type.SpecialType != SpecialType.None ||
            (known.CoreLibrary is not null &&
             SymbolEqualityComparer.Default.Equals(type.ContainingAssembly, known.CoreLibrary)))
        {
            return false;
        }

        if (known.Logger is not null)
        {
            return SymbolEqualityComparer.Default.Equals(type, known.Logger) || Implements(type, known.Logger);
        }

        if (IsMicrosoftLoggingType(type, "ILogger"))
        {
            return true;
        }

        foreach (var candidate in type.AllInterfaces)
        {
            if (IsMicrosoftLoggingType(candidate, "ILogger"))
            {
                return true;
            }
        }

        return false;
    }

    public static bool IsLogLevel(ITypeSymbol type, KnownSymbols known)
    {
        if (type.TypeKind != TypeKind.Enum)
        {
            return false;
        }

        return known.LogLevel is not null
            ? SymbolEqualityComparer.Default.Equals(type, known.LogLevel)
            : IsMicrosoftLoggingType(type, "LogLevel");
    }

    public static bool IsException(ITypeSymbol type, KnownSymbols known)
    {
        return known.Exception is not null && IsOrDerivedFrom(type, known.Exception, depth: 0);
    }

    private static bool IsOrDerivedFrom(ITypeSymbol type, INamedTypeSymbol baseType, int depth)
    {
        if (depth >= 16)
        {
            return false;
        }

        if (type is ITypeParameterSymbol typeParameter)
        {
            foreach (var constraint in typeParameter.ConstraintTypes)
            {
                if (IsOrDerivedFrom(constraint, baseType, depth + 1))
                {
                    return true;
                }
            }
        }

        for (var current = type; current != null; current = current.BaseType)
        {
            if (SymbolEqualityComparer.Default.Equals(current, baseType))
            {
                return true;
            }
        }

        return false;
    }

    public static bool IsLoggerMessageAttribute(INamedTypeSymbol? type, KnownSymbols known)
    {
        if (type is null)
        {
            return false;
        }

        return known.LoggerMessageAttribute is not null
            ? SymbolEqualityComparer.Default.Equals(type, known.LoggerMessageAttribute)
            : IsMicrosoftLoggingType(type, "LoggerMessageAttribute");
    }

    public static bool IsLoggerMessageDefine(IMethodSymbol method, KnownSymbols known)
    {
        var containing = method.ContainingType;
        if (containing is null)
        {
            return false;
        }

        var isType = known.LoggerMessage is not null
            ? SymbolEqualityComparer.Default.Equals(containing, known.LoggerMessage)
            : IsMicrosoftLoggingType(containing, "LoggerMessage");
        return isType && (method.Name is "Define" or "DefineScope");
    }

    private static bool Matches(IParameterSymbol? parameter, string propertyName)
    {
        return parameter is not null && NamesMatch(parameter.Name, propertyName);
    }

    private static bool Implements(ITypeSymbol type, INamedTypeSymbol iface)
    {
        foreach (var candidate in type.AllInterfaces)
        {
            if (SymbolEqualityComparer.Default.Equals(candidate, iface))
            {
                return true;
            }
        }

        return false;
    }

    internal static bool IsMicrosoftLoggingType(ITypeSymbol type, string metadataName) =>
        type.MetadataName == metadataName && type.ContainingType is null &&
        type.ContainingNamespace is
        {
            Name: "Logging",
            ContainingNamespace:
            {
                Name: "Extensions",
                ContainingNamespace: { Name: "Microsoft", ContainingNamespace.IsGlobalNamespace: true }
            }
        };
}
