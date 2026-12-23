using System.Text;

namespace Alexaka1.Analyzers.StructuredLogging.Classification;

internal static class PropertyNaming
{
    public static string Suggest(string propertyName, PropertyNamingStyle style)
    {
        if (string.IsNullOrEmpty(propertyName))
        {
            return propertyName;
        }

        if (style == PropertyNamingStyle.SemanticConventions)
        {
            return KeepIfNotName(propertyName, ToSemanticConventions(propertyName));
        }

        if (IsAlreadyFormatted(propertyName, style))
        {
            return propertyName;
        }

        var words = SplitWords(propertyName);
        if (words.Count == 0)
        {
            return propertyName;
        }

        var suggested = style switch
        {
            // Single-letter words merge into an acronym (`point_x_y` -> `PointXY`), so split
            // the result once more to reach a name the rule itself accepts.
            PropertyNamingStyle.CamelCase => ToCamel(SplitWords(ToCamel(words))),
            PropertyNamingStyle.SnakeCase => Join(words, '_'),
            PropertyNamingStyle.ElasticNaming => Join(words, '.'),
            _ => ToPascal(SplitWords(ToPascal(words)))
        };

        return KeepIfNotName(propertyName, suggested);
    }

    // Serilog would print the suggested hole as text (`_2fa` must not become `2fa`).
    private static string KeepIfNotName(string propertyName, string suggested) =>
        EveryPartIsName(suggested) ? suggested : propertyName;

    /// <summary>Serilog requires every dotted part of a hole name to be present and not start with a digit.</summary>
    public static bool EveryPartIsName(string name)
    {
        var atPartStart = true;
        foreach (var c in name)
        {
            if (atPartStart && (c == '.' || char.IsDigit(c)))
            {
                return false;
            }

            atPartStart = c == '.';
        }

        return !atPartStart;
    }

    public static string SuggestFromExpression(string raw, PropertyNamingStyle style)
    {
        if (string.IsNullOrEmpty(raw))
        {
            return Suggest("Value", style);
        }

        var trimmed = raw;
        if (trimmed.StartsWith("Get", StringComparison.Ordinal) && trimmed.Length > 3 && char.IsUpper(trimmed[3]))
        {
            trimmed = trimmed.Substring(3);
        }

        return Suggest(trimmed, style);
    }

    private static string ToPascal(List<string> words)
    {
        var builder = new StringBuilder();
        for (var i = 0; i < words.Count; i++)
        {
            AppendCased(builder, words[i], upperFirst: true);
        }

        return builder.ToString();
    }

    private static string ToCamel(List<string> words)
    {
        var pascal = ToPascal(words);
        if (pascal.Length == 0)
        {
            return pascal;
        }

        return char.ToLowerInvariant(pascal[0]) + pascal.Substring(1);
    }

    // Semantic Conventions attribute names:
    // lowercase ASCII, '.' namespaces, '_' within a component.
    // https://opentelemetry.io/docs/specs/semconv/general/naming/
    private static string ToSemanticConventions(string propertyName)
    {
        if (IsSemanticConventionName(propertyName))
        {
            return propertyName;
        }

        var builder = new StringBuilder(propertyName.Length);
        var segmentStart = 0;
        var wroteSegment = false;
        for (var i = 0; i <= propertyName.Length; i++)
        {
            if (i < propertyName.Length && propertyName[i] != '.')
            {
                continue;
            }

            var length = i - segmentStart;
            if (length > 0)
            {
                var words = SplitWords(propertyName.Substring(segmentStart, length), asciiOnly: true);
                if (words.Count > 0)
                {
                    if (wroteSegment)
                    {
                        builder.Append('.');
                    }

                    builder.Append(Join(words, '_'));
                    wroteSegment = true;
                }
            }

            segmentStart = i + 1;
        }

        return builder.Length == 0 ? propertyName : builder.ToString();
    }

    private static bool IsSemanticConventionName(string name)
    {
        if (!IsAsciiLowerLetter(name[0]))
        {
            return false;
        }

        var lastWasDelimiter = false;
        for (var i = 1; i < name.Length; i++)
        {
            var c = name[i];
            if (c is '.' or '_')
            {
                if (lastWasDelimiter)
                {
                    return false;
                }

                lastWasDelimiter = true;
                continue;
            }

            if (IsAsciiLowerLetter(c) || IsAsciiDigit(c))
            {
                lastWasDelimiter = false;
                continue;
            }

            return false;
        }

        return !lastWasDelimiter;
    }

    private static bool IsAlreadyFormatted(string name, PropertyNamingStyle style)
    {
        switch (style)
        {
            case PropertyNamingStyle.PascalCase:
                return IsAlreadyPascalOrCamel(name, upperFirst: true);
            case PropertyNamingStyle.CamelCase:
                return IsAlreadyPascalOrCamel(name, upperFirst: false);
            case PropertyNamingStyle.SnakeCase:
                return IsAlreadySeparatedLower(name, '_');
            case PropertyNamingStyle.ElasticNaming:
                return IsAlreadySeparatedLower(name, '.');
            default:
                return false;
        }
    }

    private static bool IsAlreadyPascalOrCamel(string name, bool upperFirst)
    {
        var first = name[0];
        if (upperFirst ? !IsAsciiUpperLetter(first) : !IsAsciiLowerLetter(first))
        {
            return false;
        }

        var prevUpper = upperFirst;
        for (var i = 1; i < name.Length; i++)
        {
            var c = name[i];
            if (IsAsciiLowerLetter(c) || IsAsciiDigit(c))
            {
                prevUpper = false;
                continue;
            }

            if (IsAsciiUpperLetter(c))
            {
                if (prevUpper)
                {
                    return false;
                }

                prevUpper = true;
                continue;
            }

            return false;
        }

        return true;
    }

    private static bool IsAlreadySeparatedLower(string name, char separator)
    {
        if (!IsAsciiLowerLetter(name[0]) && !IsAsciiDigit(name[0]))
        {
            return false;
        }

        var lastWasSeparator = false;
        for (var i = 1; i < name.Length; i++)
        {
            var c = name[i];
            if (c == separator)
            {
                if (lastWasSeparator)
                {
                    return false;
                }

                lastWasSeparator = true;
                continue;
            }

            if (IsAsciiLowerLetter(c) || IsAsciiDigit(c))
            {
                lastWasSeparator = false;
                continue;
            }

            return false;
        }

        return !lastWasSeparator;
    }

    private static bool IsAsciiUpperLetter(char c) => (uint)(c - 'A') <= 'Z' - 'A';

    private static bool IsAsciiLowerLetter(char c) => (uint)(c - 'a') <= 'z' - 'a';

    private static bool IsAsciiDigit(char c) => (uint)(c - '0') <= 9;

    private static bool IsAsciiLetterOrDigit(char c) =>
        IsAsciiLowerLetter(c) || ((uint)(c - 'A') <= 'Z' - 'A') || IsAsciiDigit(c);

    private static string Join(List<string> words, char separator)
    {
        var builder = new StringBuilder();
        for (var i = 0; i < words.Count; i++)
        {
            if (i > 0)
            {
                builder.Append(separator);
            }

            var word = words[i];
            for (var j = 0; j < word.Length; j++)
            {
                builder.Append(char.ToLowerInvariant(word[j]));
            }
        }

        return builder.ToString();
    }

    private static void AppendCased(StringBuilder builder, string word, bool upperFirst)
    {
        if (word.Length == 0)
        {
            return;
        }

        builder.Append(upperFirst ? char.ToUpperInvariant(word[0]) : char.ToLowerInvariant(word[0]));
        for (var i = 1; i < word.Length; i++)
        {
            builder.Append(char.ToLowerInvariant(word[i]));
        }
    }

    // The final `s` in `URLs` or `UserIDs` belongs to the acronym.
    private static bool IsPluralAcronymEnd(string name, int index) =>
        name[index] == 's' && (index + 1 == name.Length || !char.IsLetterOrDigit(name[index + 1]));

    internal static List<string> SplitWords(string name, bool asciiOnly = false)
    {
        var words = new List<string>();
        var builder = new StringBuilder();

        void Flush()
        {
            if (builder.Length > 0)
            {
                words.Add(builder.ToString());
                builder.Clear();
            }
        }

        for (var i = 0; i < name.Length; i++)
        {
            var c = name[i];
            if (asciiOnly ? !IsAsciiLetterOrDigit(c) : !char.IsLetterOrDigit(c))
            {
                Flush();
                continue;
            }

            if (builder.Length > 0)
            {
                var prev = builder[builder.Length - 1];
                var next = i + 1 < name.Length ? name[i + 1] : '\0';
                var lowerToUpper = char.IsLower(prev) && char.IsUpper(c);
                var digitToUpper = char.IsDigit(prev) && char.IsUpper(c);
                var acronymBoundary =
                    char.IsUpper(prev) && char.IsUpper(c) && char.IsLetter(next) && char.IsLower(next) &&
                    !IsPluralAcronymEnd(name, i + 1);
                if (lowerToUpper || digitToUpper || acronymBoundary)
                {
                    Flush();
                }
            }

            builder.Append(c);
        }

        Flush();
        return words;
    }
}
