namespace Alexaka1.Analyzers.StructuredLogging.Parsing;

internal sealed class ParsedTemplate
{
    public static ParsedTemplate Empty { get; } = new(
        Array.Empty<PropertyHole>(),
        namedProperties: null,
        positionalProperties: null,
        isMixed: false,
        hasUnrecognizedHole: false);

    public ParsedTemplate(
        PropertyHole[] properties,
        PropertyHole[]? namedProperties,
        PropertyHole[]? positionalProperties,
        bool isMixed,
        bool hasUnrecognizedHole)
    {
        Properties = properties;
        NamedProperties = namedProperties;
        PositionalProperties = positionalProperties;
        IsMixed = isMixed;
        HasUnrecognizedHole = hasUnrecognizedHole;
    }

    public PropertyHole[] Properties { get; }

    /// <summary>
    /// Named (or mixed) holes. Null when the template is empty of holes or all-positional. When every named
    /// hole is text to the logging library, only those holes, next to <see cref="PositionalProperties" />.
    /// </summary>
    public PropertyHole[]? NamedProperties { get; }

    /// <summary>
    /// Positional holes when every hole that binds an argument is positional. Null otherwise.
    /// </summary>
    public PropertyHole[]? PositionalProperties { get; }

    public bool IsMixed { get; }

    /// <summary>
    /// True when the template has a closed <c>{...}</c> that this parser reads as text. Microsoft.Extensions.Logging
    /// and NLog accept almost any name, such as <c>{Elapsed (ms)}</c>, so it can still consume an argument there.
    /// </summary>
    public bool HasUnrecognizedHole { get; }
}
