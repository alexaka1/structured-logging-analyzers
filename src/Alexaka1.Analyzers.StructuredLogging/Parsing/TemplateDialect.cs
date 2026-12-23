namespace Alexaka1.Analyzers.StructuredLogging.Parsing;

internal enum TemplateDialect
{
    /// <summary>Holes named with whitespace or a leading digit are literal text, and <c>{user-id}</c> is not a hole.</summary>
    Serilog,

    /// <summary>Microsoft.Extensions.Logging and NLog also accept whitespace and <c>-</c> in hole names.</summary>
    MicrosoftOrNLog
}
