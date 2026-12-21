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
        INamedTypeSymbol? serilogLog,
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
        SerilogLog = serilogLog;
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

    public INamedTypeSymbol? SerilogLog { get; }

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
        SymbolMatch serilogLogs = default;
        SymbolMatch serilogAttributes = default;
        SymbolMatch nlogAttributes = default;
        SymbolMatch nlogLoggers = default;
        SymbolMatch zloggerExtensions = default;

        ScanAssembly(
            compilation.Assembly,
            ref genericLoggers,
            ref loggers,
            ref loggerExtensions,
            ref loggerMessages,
            ref logLevels,
            ref loggerMessageAttributes,
            ref serilogLoggers,
            ref serilogLogs,
            ref serilogAttributes,
            ref nlogAttributes,
            ref nlogLoggers,
            ref zloggerExtensions);

        foreach (var assembly in compilation.SourceModule.ReferencedAssemblySymbols)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ScanAssembly(
                assembly,
                ref genericLoggers,
                ref loggers,
                ref loggerExtensions,
                ref loggerMessages,
                ref logLevels,
                ref loggerMessageAttributes,
                ref serilogLoggers,
                ref serilogLogs,
                ref serilogAttributes,
                ref nlogAttributes,
                ref nlogLoggers,
                ref zloggerExtensions);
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
            serilogLogs.Unambiguous,
            zloggerExtensions.Unambiguous,
            hasAnyLoggingLibrary,
            hasMicrosoftLogging,
            genericLoggers.HasAny);
    }

    private static void ScanAssembly(
        IAssemblySymbol assembly,
        ref SymbolMatch genericLoggers,
        ref SymbolMatch loggers,
        ref SymbolMatch loggerExtensions,
        ref SymbolMatch loggerMessages,
        ref SymbolMatch logLevels,
        ref SymbolMatch loggerMessageAttributes,
        ref SymbolMatch serilogLoggers,
        ref SymbolMatch serilogLogs,
        ref SymbolMatch serilogAttributes,
        ref SymbolMatch nlogAttributes,
        ref SymbolMatch nlogLoggers,
        ref SymbolMatch zloggerExtensions)
    {
        var namespaces = assembly.NamespaceNames;
        if (namespaces.Contains("Logging"))
        {
            genericLoggers.Add(assembly.GetTypeByMetadataName("Microsoft.Extensions.Logging.ILogger`1"));
            loggers.Add(assembly.GetTypeByMetadataName("Microsoft.Extensions.Logging.ILogger"));
            loggerExtensions.Add(assembly.GetTypeByMetadataName("Microsoft.Extensions.Logging.LoggerExtensions"));
            loggerMessages.Add(assembly.GetTypeByMetadataName("Microsoft.Extensions.Logging.LoggerMessage"));
            logLevels.Add(assembly.GetTypeByMetadataName("Microsoft.Extensions.Logging.LogLevel"));
            loggerMessageAttributes.Add(
                assembly.GetTypeByMetadataName("Microsoft.Extensions.Logging.LoggerMessageAttribute"));
        }

        if (namespaces.Contains("Serilog"))
        {
            serilogLoggers.Add(assembly.GetTypeByMetadataName("Serilog.ILogger"));
            serilogLogs.Add(assembly.GetTypeByMetadataName("Serilog.Log"));
            serilogAttributes.Add(
                assembly.GetTypeByMetadataName("Serilog.Core.MessageTemplateFormatMethodAttribute"));
        }

        if (namespaces.Contains("NLog"))
        {
            nlogLoggers.Add(assembly.GetTypeByMetadataName("NLog.ILogger"));
            nlogAttributes.Add(assembly.GetTypeByMetadataName("NLog.MessageTemplateFormatMethodAttribute"));
        }

        if (namespaces.Contains("ZLogger"))
        {
            zloggerExtensions.Add(assembly.GetTypeByMetadataName("ZLogger.ZLoggerExtensions"));
        }
    }

    private struct SymbolMatch
    {
        private INamedTypeSymbol? _symbol;
        private int _count;

        public bool HasAny => _count > 0;

        public INamedTypeSymbol? Unambiguous => _count == 1 ? _symbol : null;

        public void Add(INamedTypeSymbol? candidate)
        {
            if (candidate is null)
            {
                return;
            }

            if (_count == 0)
            {
                _symbol = candidate;
                _count = 1;
            }
            else if (!SymbolEqualityComparer.Default.Equals(_symbol, candidate))
            {
                _symbol = null;
                _count++;
            }
        }
    }
}
