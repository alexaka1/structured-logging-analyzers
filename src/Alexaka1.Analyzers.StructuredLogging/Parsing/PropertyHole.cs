namespace Alexaka1.Analyzers.StructuredLogging.Parsing;

internal readonly struct PropertyHole
{
    public PropertyHole(
        string propertyName,
        int startIndex,
        int length,
        int nameStartIndex,
        int nameLength,
        DestructuringKind destructuring,
        string? format,
        string? alignment,
        bool isPositional,
        bool bindsArgument)
    {
        PropertyName = propertyName;
        StartIndex = startIndex;
        Length = length;
        NameStartIndex = nameStartIndex;
        NameLength = nameLength;
        Destructuring = destructuring;
        Format = format;
        Alignment = alignment;
        IsPositional = isPositional;
        BindsArgument = bindsArgument;
    }

    public string PropertyName { get; }

    public int StartIndex { get; }

    public int Length { get; }

    public int NameStartIndex { get; }

    public int NameLength { get; }

    public DestructuringKind Destructuring { get; }

    public string? Format { get; }

    public string? Alignment { get; }

    public bool IsPositional { get; }

    /// <summary>False when the logging library prints the hole as text, so it consumes no argument.</summary>
    public bool BindsArgument { get; }

    public bool TryGetPositionalIndex(out int index)
    {
        if (IsPositional &&
            int.TryParse(PropertyName, NumberStyles.None, CultureInfo.InvariantCulture, out index))
        {
            return true;
        }

        index = -1;
        return false;
    }
}
