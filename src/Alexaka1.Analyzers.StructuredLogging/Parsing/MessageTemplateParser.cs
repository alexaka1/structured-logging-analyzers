using Alexaka1.Analyzers.StructuredLogging.Classification;

namespace Alexaka1.Analyzers.StructuredLogging.Parsing;

/// <summary>
/// Parses the shared message-template grammar documented in
/// docs/behavior.md. See PROVENANCE.md for implementation lineage.
/// </summary>
internal static class MessageTemplateParser
{
    public static ParsedTemplate Parse(string template, TemplateDialect dialect)
    {
        if (template is null)
        {
            throw new ArgumentNullException(nameof(template));
        }

        if (template.Length == 0)
        {
            return ParsedTemplate.Empty;
        }

        var hasFirst = false;
        var hasUnrecognizedHole = false;
        PropertyHole firstHole = default;
        List<PropertyHole>? holes = null;
        var index = 0;
        while (index < template.Length)
        {
            var open = FindUnescapedOpenBrace(template, index);
            if (open < 0)
            {
                break;
            }

            if (TryReadHole(template, open, dialect, out var hole, out var consumedThrough))
            {
                if (!hasFirst)
                {
                    firstHole = hole;
                    hasFirst = true;
                }
                else
                {
                    if (holes is null)
                    {
                        holes = new List<PropertyHole>(4) { firstHole };
                    }

                    holes.Add(hole);
                }
            }
            else
            {
                hasUnrecognizedHole |= template[consumedThrough - 1] == '}';
            }

            // Logging libraries emit a malformed hole as text through its closing brace,
            // so a `{` inside it does not start another hole.
            index = consumedThrough;
        }

        if (!hasFirst)
        {
            return hasUnrecognizedHole
                ? new ParsedTemplate([], namedProperties: null, positionalProperties: null, isMixed: false,
                    hasUnrecognizedHole: true)
                : ParsedTemplate.Empty;
        }

        if (holes is null)
        {
            var single = new[] { firstHole };
            return firstHole.IsPositional
                ? new ParsedTemplate(single, namedProperties: null, positionalProperties: single, isMixed: false,
                    hasUnrecognizedHole)
                : new ParsedTemplate(single, namedProperties: single, positionalProperties: null, isMixed: false,
                    hasUnrecognizedHole);
        }

        return Classify(holes, hasUnrecognizedHole);
    }

    private static int FindUnescapedOpenBrace(string template, int start)
    {
        var i = start;
        while (i < template.Length)
        {
            var c = template[i];
            if (c == '{')
            {
                if (i + 1 < template.Length && template[i + 1] == '{')
                {
                    i += 2;
                    continue;
                }

                return i;
            }

            if (c == '}' && i + 1 < template.Length && template[i + 1] == '}')
            {
                i += 2;
                continue;
            }

            i++;
        }

        return -1;
    }

    private static bool TryReadHole(
        string template,
        int open,
        TemplateDialect dialect,
        out PropertyHole hole,
        out int next)
    {
        hole = default;
        var scan = template.IndexOf('}', open + 1);
        if (scan < 0)
        {
            next = template.Length;
            return false;
        }

        next = scan + 1;
        var interiorStart = open + 1;
        var interiorLength = scan - interiorStart;
        if (interiorLength == 0)
        {
            return false;
        }

        if (!TrySplitInterior(
                template,
                interiorStart,
                scan,
                out var nameEnd,
                out var alignmentStart,
                out var alignmentLength,
                out var formatStart,
                out var formatLength))
        {
            return false;
        }

        var destructuring = DestructuringKind.Default;
        var nameStart = interiorStart;
        if (nameStart < nameEnd && TryReadDestructuring(template[nameStart], out destructuring))
        {
            nameStart++;
        }

        var nameLength = nameEnd - nameStart;
        if (nameLength == 0)
        {
            return false;
        }

        var allAsciiDigits = true;
        var hasWhitespace = false;
        for (var i = nameStart; i < nameEnd; i++)
        {
            var ch = template[i];
            if (ch < '0' || ch > '9')
            {
                allAsciiDigits = false;
                hasWhitespace |= ch == ' ';
                if (!IsNameChar(ch, dialect))
                {
                    return false;
                }
            }
        }

        if (dialect == TemplateDialect.MicrosoftOrNLog && alignmentLength > 0)
        {
            while (alignmentLength > 0 && template[alignmentStart] == ' ')
            {
                alignmentStart++;
                alignmentLength--;
            }

            while (alignmentLength > 0 && template[alignmentStart + alignmentLength - 1] == ' ')
            {
                alignmentLength--;
            }

            if (alignmentLength == 0)
            {
                return false;
            }
        }

        if (alignmentLength > 0)
        {
            var digitStart = template[alignmentStart] == '-' ? alignmentStart + 1 : alignmentStart;
            var alignmentEnd = alignmentStart + alignmentLength;
            if (digitStart == alignmentEnd)
            {
                return false;
            }

            for (var i = digitStart; i < alignmentEnd; i++)
            {
                var ch = template[i];
                if (ch < '0' || ch > '9')
                {
                    return false;
                }
            }
        }

        var name = template.Substring(nameStart, nameLength);
        var raw = template.Substring(open, next - open);
        var alignment = alignmentLength > 0 ? template.Substring(alignmentStart, alignmentLength) : null;
        var format = formatLength > 0 ? template.Substring(formatStart, formatLength) : null;
        var positional = allAsciiDigits &&
                         int.TryParse(name, NumberStyles.None, CultureInfo.InvariantCulture, out var position) &&
                         position >= 0;
        hole = new PropertyHole(
            name,
            raw,
            open,
            nameStart,
            nameLength,
            destructuring,
            format,
            alignment,
            positional,
            bindsArgument: dialect != TemplateDialect.Serilog ||
                           (!hasWhitespace && (ExpressionPropertyName.IsPositionalName(name) ||
                                               PropertyNaming.EveryPartIsName(name))));
        return true;
    }

    private static bool TrySplitInterior(
        string template,
        int start,
        int end,
        out int nameEnd,
        out int alignmentStart,
        out int alignmentLength,
        out int formatStart,
        out int formatLength)
    {
        var colon = -1;
        var comma = -1;
        for (var i = start; i < end; i++)
        {
            var c = template[i];
            if (c == ':')
            {
                colon = i;
                break;
            }

            if (c == ',' && comma < 0)
            {
                comma = i;
            }
        }

        if (colon < 0 && comma < 0)
        {
            nameEnd = end;
            alignmentStart = 0;
            alignmentLength = 0;
            formatStart = 0;
            formatLength = 0;
            return true;
        }

        if (comma < 0)
        {
            nameEnd = colon;
            alignmentStart = 0;
            alignmentLength = 0;
            formatStart = colon + 1;
            formatLength = end - formatStart;
            return true;
        }

        nameEnd = comma;
        if (colon < 0)
        {
            alignmentStart = comma + 1;
            alignmentLength = end - alignmentStart;
            formatStart = 0;
            formatLength = 0;
            return alignmentLength > 0;
        }

        alignmentStart = comma + 1;
        alignmentLength = colon - alignmentStart;
        if (alignmentLength <= 0)
        {
            formatStart = 0;
            formatLength = 0;
            return false;
        }

        formatStart = colon + 1;
        formatLength = end - formatStart;
        return true;
    }

    private static bool TryReadDestructuring(char c, out DestructuringKind kind)
    {
        switch (c)
        {
            case '@':
                kind = DestructuringKind.Destructure;
                return true;
            case '$':
                kind = DestructuringKind.Stringify;
                return true;
            default:
                kind = DestructuringKind.Default;
                return false;
        }
    }

    private static bool IsNameChar(char c, TemplateDialect dialect)
    {
        return char.IsLetterOrDigit(c) || c == '_' || c == '.' || c == ' ' ||
               (c == '-' && dialect == TemplateDialect.MicrosoftOrNLog);
    }

    private static ParsedTemplate Classify(List<PropertyHole> holes, bool hasUnrecognizedHole)
    {
        var properties = holes.ToArray();
        var allPositional = true;
        var anyPositional = false;
        var anyBoundName = false;
        for (var i = 0; i < properties.Length; i++)
        {
            if (properties[i].IsPositional)
            {
                anyPositional = true;
            }
            else
            {
                allPositional = false;
                anyBoundName |= properties[i].BindsArgument;
            }
        }

        if (allPositional)
        {
            return new ParsedTemplate(properties, namedProperties: null, positionalProperties: properties,
                isMixed: false, hasUnrecognizedHole);
        }

        if (anyPositional && !anyBoundName)
        {
            // The names are only text to the logging library, so the template is still positional.
            return new ParsedTemplate(
                properties,
                namedProperties: Array.FindAll(properties, hole => !hole.IsPositional),
                positionalProperties: Array.FindAll(properties, hole => hole.IsPositional),
                isMixed: false, hasUnrecognizedHole);
        }

        return new ParsedTemplate(
            properties,
            namedProperties: properties,
            positionalProperties: null,
            isMixed: anyPositional, hasUnrecognizedHole);
    }
}
