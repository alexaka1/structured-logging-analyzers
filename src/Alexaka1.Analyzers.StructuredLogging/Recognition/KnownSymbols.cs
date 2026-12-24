using Microsoft.CodeAnalysis;

namespace Alexaka1.Analyzers.StructuredLogging.Recognition;

internal sealed class KnownSymbols
{
    private KnownSymbols(
        IAssemblySymbol? coreLibrary,
        INamedTypeSymbol? exception,
        INamedTypeSymbol? genericLogger,
        INamedTypeSymbol? logger,
        INamedTypeSymbol? loggerExtensions,
        INamedTypeSymbol? logLevel,
        INamedTypeSymbol? loggerMessageAttribute,
        INamedTypeSymbol? loggerMessage,
        INamedTypeSymbol? serilogLogger,
        INamedTypeSymbol? zloggerExtensions,
        bool hasAnyLoggingLibrary,
        bool hasMicrosoftLogging,
        bool hasGenericMicrosoftLogger)
    {
        CoreLibrary = coreLibrary;
        Exception = exception;
        GenericLogger = genericLogger;
        Logger = logger;
        LoggerExtensions = loggerExtensions;
        LogLevel = logLevel;
        LoggerMessageAttribute = loggerMessageAttribute;
        LoggerMessage = loggerMessage;
        SerilogLogger = serilogLogger;
        ZLoggerExtensions = zloggerExtensions;
        HasAnyLoggingLibrary = hasAnyLoggingLibrary;
        HasMicrosoftLogging = hasMicrosoftLogging;
        HasGenericMicrosoftLogger = hasGenericMicrosoftLogger;
    }

    public IAssemblySymbol? CoreLibrary { get; }

    public INamedTypeSymbol? Exception { get; }

    public INamedTypeSymbol? GenericLogger { get; }

    public INamedTypeSymbol? Logger { get; }

    public INamedTypeSymbol? LoggerExtensions { get; }

    public INamedTypeSymbol? LogLevel { get; }

    public INamedTypeSymbol? LoggerMessageAttribute { get; }

    public INamedTypeSymbol? LoggerMessage { get; }

    public INamedTypeSymbol? SerilogLogger { get; }

    public INamedTypeSymbol? ZLoggerExtensions { get; }

    public bool HasAnyLoggingLibrary { get; }

    public bool HasMicrosoftLogging { get; }

    public bool HasGenericMicrosoftLogger { get; }

    public static KnownSymbols Resolve(Compilation compilation, CancellationToken cancellationToken = default)
    {
        var coreLibrary = compilation.GetSpecialType(SpecialType.System_Object).ContainingAssembly;
        var exception = coreLibrary?.GetTypeByMetadataName("System.Exception")
                        ?? compilation.GetTypeByMetadataName("System.Exception");

        SymbolMatch genericLoggers = default;
        SymbolMatch loggers = default;
        SymbolMatch loggerExtensions = default;
        SymbolMatch loggerMessages = default;
        SymbolMatch logLevels = default;
        SymbolMatch loggerMessageAttributes = default;
        SymbolMatch serilogLoggers = default;
        SymbolMatch serilogAttributes = default;
        SymbolMatch nlogAttributes = default;
        SymbolMatch nlogLoggers = default;
        SymbolMatch zloggerExtensions = default;

        foreach (var root in GetRootNamespaces(compilation))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (Find(Find(Find(root, "Microsoft"), "Extensions"), "Logging") is { } microsoft)
            {
                genericLoggers.Add(microsoft, "ILogger", arity: 1);
                loggers.Add(microsoft, "ILogger");
                loggerExtensions.Add(microsoft, "LoggerExtensions");
                loggerMessages.Add(microsoft, "LoggerMessage");
                logLevels.Add(microsoft, "LogLevel");
                loggerMessageAttributes.Add(microsoft, "LoggerMessageAttribute");
            }

            if (Find(root, "Serilog") is { } serilog)
            {
                serilogLoggers.Add(serilog, "ILogger");
                if (Find(serilog, "Core") is { } core)
                {
                    serilogAttributes.Add(core, "MessageTemplateFormatMethodAttribute");
                }
            }

            if (Find(root, "NLog") is { } nlog)
            {
                nlogLoggers.Add(nlog, "ILogger");
                nlogAttributes.Add(nlog, "MessageTemplateFormatMethodAttribute");
            }

            if (Find(root, "ZLogger") is { } zlogger)
            {
                zloggerExtensions.Add(zlogger, "ZLoggerExtensions");
            }
        }

        var hasMicrosoftLogging =
            loggers.HasAny || loggerExtensions.HasAny || loggerMessages.HasAny;
        var hasAnyLoggingLibrary = hasMicrosoftLogging ||
                                   serilogLoggers.HasAny ||
                                   serilogAttributes.HasAny ||
                                   nlogAttributes.HasAny ||
                                   nlogLoggers.HasAny ||
                                   zloggerExtensions.HasAny;
        if (!hasAnyLoggingLibrary)
        {
            hasAnyLoggingLibrary = compilation.ContainsSymbolsWithName(
                "MessageTemplateFormatMethodAttribute",
                SymbolFilter.Type,
                cancellationToken);
        }

        return new KnownSymbols(
            coreLibrary,
            exception,
            genericLoggers.Unambiguous,
            loggers.Unambiguous,
            loggerExtensions.Unambiguous,
            logLevels.Unambiguous,
            loggerMessageAttributes.Unambiguous,
            loggerMessages.Unambiguous,
            serilogLoggers.Unambiguous,
            zloggerExtensions.Unambiguous,
            hasAnyLoggingLibrary,
            hasMicrosoftLogging,
            genericLoggers.HasAny);
    }

    /// <summary>
    /// The binder resolves names through the same merged namespaces, so these lookups reuse its work.
    /// <c>IAssemblySymbol.NamespaceNames</c> would enumerate every type of every reference instead.
    /// </summary>
    private static IEnumerable<INamespaceSymbol> GetRootNamespaces(Compilation compilation)
    {
        yield return compilation.GlobalNamespace;

        // The merged namespace leaves out references that only an `extern alias` can reach.
        foreach (var reference in compilation.References)
        {
            var aliases = reference.Properties.Aliases;
            if (!aliases.IsDefaultOrEmpty && !aliases.Contains(MetadataReferenceProperties.GlobalAlias) &&
                compilation.GetAssemblyOrModuleSymbol(reference) is IAssemblySymbol assembly)
            {
                yield return assembly.GlobalNamespace;
            }
        }
    }

    private static INamespaceSymbol? Find(INamespaceSymbol? parent, string name)
    {
        if (parent is null)
        {
            return null;
        }

        // The overload on INamespaceSymbol is an iterator.
        foreach (var member in ((INamespaceOrTypeSymbol)parent).GetMembers(name))
        {
            if (member is INamespaceSymbol found)
            {
                return found;
            }
        }

        return null;
    }

    private struct SymbolMatch
    {
        private INamedTypeSymbol? _symbol;
        private int _count;

        public bool HasAny => _count > 0;

        public INamedTypeSymbol? Unambiguous => _count == 1 ? _symbol : null;

        public void Add(INamespaceSymbol containing, string name, int arity = 0)
        {
            foreach (var candidate in containing.GetTypeMembers(name, arity))
            {
                // Only its own file can use a `file` type, so it never stands for the library.
                if (candidate.IsFileLocal)
                {
                    continue;
                }

                if (_count == 0)
                {
                    _symbol = candidate;
                    _count = 1;
                }
                else if (!SymbolEqualityComparer.Default.Equals(_symbol, candidate))
                {
                    _count++;
                }
            }
        }
    }
}
