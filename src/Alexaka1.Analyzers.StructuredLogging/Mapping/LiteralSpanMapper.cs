using System.Text;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Alexaka1.Analyzers.StructuredLogging.Mapping;

internal readonly struct MappedChar
{
    public MappedChar(TextSpan sourceSpan)
    {
        SourceSpan = sourceSpan;
    }

    public TextSpan SourceSpan { get; }
}

internal sealed class TemplateSourceMap
{
    private readonly int _directSourceStart;
    private readonly MappedChar[]? _map;

    public TemplateSourceMap(string value, MappedChar[] map, ExpressionSyntax expression, bool allowRewrite)
    {
        Value = value;
        _map = map;
        _directSourceStart = -1;
        Expression = expression;
        AllowRewrite = allowRewrite;
    }

    public TemplateSourceMap(string value, int directSourceStart, ExpressionSyntax expression)
    {
        Value = value;
        _directSourceStart = directSourceStart;
        Expression = expression;
        AllowRewrite = true;
    }

    public string Value { get; }

    public ExpressionSyntax Expression { get; }

    public bool AllowRewrite { get; }

    public TextSpan? TryGetSpan(int logicalStart, int length)
    {
        if (logicalStart < 0 || length <= 0)
        {
            return null;
        }

        if (_directSourceStart >= 0)
        {
            if (logicalStart >= Value.Length)
            {
                return null;
            }

            var actualLength = Math.Min(length, Value.Length - logicalStart);
            return new TextSpan(_directSourceStart + logicalStart, actualLength);
        }

        var map = _map!;
        if (logicalStart >= map.Length)
        {
            return null;
        }

        var endIndex = logicalStart + length - 1;
        if (endIndex >= map.Length)
        {
            endIndex = map.Length - 1;
        }

        var start = map[logicalStart].SourceSpan.Start;
        var end = map[endIndex].SourceSpan.End;
        if (end < start)
        {
            return null;
        }

        return TextSpan.FromBounds(start, end);
    }

    public int? TryGetSourceStart(int logicalIndex)
    {
        if (logicalIndex < 0)
        {
            return null;
        }

        if (_directSourceStart >= 0)
        {
            return logicalIndex < Value.Length ? _directSourceStart + logicalIndex : null;
        }

        var map = _map!;
        if (logicalIndex >= map.Length)
        {
            return null;
        }

        return map[logicalIndex].SourceSpan.Start;
    }
}

internal static class LiteralSpanMapper
{
    internal static bool InterpolatedTextUsesDoubleBraceEscapes(
        InterpolatedStringExpressionSyntax interpolated)
    {
        return !IsRawInterpolated(interpolated) || CountDollarSigns(interpolated.StringStartToken.Text) == 1;
    }

    public static bool TryMap(SemanticModel model, ExpressionSyntax expression, CancellationToken cancellationToken,
        out TemplateSourceMap map)
    {
        var unwrapped = Unwrap(expression);
        if (unwrapped is LiteralExpressionSyntax literal && literal.IsKind(SyntaxKind.StringLiteralExpression))
        {
            return TryMapSingleLiteral(literal.Token, expression, out map);
        }

        var fragments = new List<(string Value, MappedChar[] Chars)>();
        if (!TryCollect(model, unwrapped, fragments, cancellationToken))
        {
            map = null!;
            return false;
        }

        if (fragments.Count == 1)
        {
            var single = fragments[0];
            map = new TemplateSourceMap(single.Value, single.Chars, expression, allowRewrite: true);
            return true;
        }

        var total = 0;
        for (var i = 0; i < fragments.Count; i++)
        {
            total += fragments[i].Value.Length;
        }

        var builder = new MappedChar[total];
        var text = new char[total];
        var offset = 0;
        for (var i = 0; i < fragments.Count; i++)
        {
            var fragment = fragments[i];
            fragment.Value.CopyTo(0, text, offset, fragment.Value.Length);
            Array.Copy(fragment.Chars, 0, builder, offset, fragment.Chars.Length);
            offset += fragment.Value.Length;
        }

        map = new TemplateSourceMap(new string(text), builder, expression, allowRewrite: true);
        return true;
    }

    private static bool TryMapSingleLiteral(
        SyntaxToken token,
        ExpressionSyntax expression,
        out TemplateSourceMap map)
    {
        var value = token.ValueText;
        var source = token.Text;
        var spanStart = token.SpanStart;

        if (source.Length == value.Length + 2 && source[0] == '"' && source[source.Length - 1] == '"')
        {
            map = new TemplateSourceMap(value, spanStart + 1, expression);
            return true;
        }

        if (source.Length == value.Length + 3 &&
            source[0] == '@' &&
            source[1] == '"' &&
            source[source.Length - 1] == '"')
        {
            map = new TemplateSourceMap(value, spanStart + 2, expression);
            return true;
        }

        if (!TryMapLiteralToken(token, out var mappedValue, out var chars))
        {
            map = null!;
            return false;
        }

        map = new TemplateSourceMap(mappedValue, chars, expression, allowRewrite: true);
        return true;
    }

    public static bool TryGetConstantText(SemanticModel model, ExpressionSyntax expression,
        CancellationToken cancellationToken, out string text)
    {
        var constant = model.GetConstantValue(expression, cancellationToken);
        if (constant.HasValue && constant.Value is string s)
        {
            text = s;
            return true;
        }

        text = null!;
        return false;
    }

    private static bool TryCollect(
        SemanticModel model,
        ExpressionSyntax expression,
        List<(string Value, MappedChar[] Chars)> fragments,
        CancellationToken cancellationToken)
    {
        expression = Unwrap(expression);

        if (expression is BinaryExpressionSyntax binary && binary.IsKind(SyntaxKind.AddExpression))
        {
            return TryCollect(model, binary.Left, fragments, cancellationToken) &&
                   TryCollect(model, binary.Right, fragments, cancellationToken);
        }

        if (expression is LiteralExpressionSyntax literal && literal.IsKind(SyntaxKind.StringLiteralExpression))
        {
            return TryMapLiteral(literal.Token, fragments);
        }

        if (expression is InterpolatedStringExpressionSyntax interpolated)
        {
            return TryMapConstantInterpolation(model, interpolated, fragments, cancellationToken);
        }

        return false;
    }

    internal static ExpressionSyntax Unwrap(ExpressionSyntax expression)
    {
        while (true)
        {
            switch (expression)
            {
                case ParenthesizedExpressionSyntax parenthesized:
                    expression = parenthesized.Expression;
                    continue;
                case CastExpressionSyntax cast:
                    expression = cast.Expression;
                    continue;
                case PostfixUnaryExpressionSyntax suppression
                    when suppression.IsKind(SyntaxKind.SuppressNullableWarningExpression):
                    expression = suppression.Operand;
                    continue;
                default:
                    return expression;
            }
        }
    }

    private static bool TryMapLiteral(
        SyntaxToken token,
        List<(string Value, MappedChar[] Chars)> fragments)
    {
        if (!TryMapLiteralToken(token, out var value, out var map))
        {
            return false;
        }

        fragments.Add((value, map));
        return true;
    }

    private static bool TryMapLiteralToken(
        SyntaxToken token,
        out string value,
        out MappedChar[] map)
    {
        value = token.ValueText;
        var source = token.Text;
        var spanStart = token.SpanStart;

        if (IsRaw(source))
        {
            return TryMapRaw(source, spanStart, value, out map);
        }

        map = IsVerbatim(source)
            ? MapVerbatim(source, spanStart, value)
            : MapRegular(source, spanStart, value);
        return true;
    }

    private static bool TryMapConstantInterpolation(
        SemanticModel model,
        InterpolatedStringExpressionSyntax interpolated,
        List<(string Value, MappedChar[] Chars)> fragments,
        CancellationToken cancellationToken)
    {
        var constant = model.GetConstantValue(interpolated, cancellationToken);
        if (!constant.HasValue || constant.Value is not string constantText)
        {
            return false;
        }

        foreach (var content in interpolated.Contents)
        {
            if (content is not InterpolatedStringTextSyntax)
            {
                return false;
            }
        }

        if (IsRawInterpolated(interpolated) &&
            TryMapRaw(interpolated.ToString(), interpolated.SpanStart, constantText, out var rawMap))
        {
            fragments.Add((constantText, rawMap));
            return true;
        }

        var values = new StringBuilder();
        foreach (var content in interpolated.Contents)
        {
            var text = (InterpolatedStringTextSyntax)content;
            if (!TryMapInterpolatedText(interpolated, text.TextToken, out var value, out var map))
            {
                return false;
            }

            values.Append(value);
            fragments.Add((value, map));
        }

        return string.Equals(values.ToString(), constantText, StringComparison.Ordinal);
    }

    private static bool TryMapInterpolatedText(
        InterpolatedStringExpressionSyntax interpolated,
        SyntaxToken token,
        out string value,
        out MappedChar[] map)
    {
        var source = token.Text;
        var builder = new StringBuilder(source.Length);
        var chars = new List<MappedChar>(source.Length);
        var spanStart = token.SpanStart;
        var raw = IsRawInterpolated(interpolated);
        var verbatim = IsVerbatimInterpolated(interpolated);
        var decodeBraces = InterpolatedTextUsesDoubleBraceEscapes(interpolated);
        for (var i = 0; i < source.Length; i++)
        {
            var current = source[i];
            if (!raw && !verbatim && current == '\\')
            {
                var escapeStart = i;
                i++;
                if (!TryReadInterpolatedEscape(source, ref i, out var escaped))
                {
                    value = null!;
                    map = Array.Empty<MappedChar>();
                    return false;
                }

                builder.Append(escaped);
                var span = new TextSpan(spanStart + escapeStart, i - escapeStart);
                for (var j = 0; j < escaped.Length; j++)
                {
                    chars.Add(new MappedChar(span));
                }

                i--;
                continue;
            }

            if (verbatim && current == '"' &&
                i + 1 < source.Length &&
                source[i + 1] == '"')
            {
                builder.Append('"');
                chars.Add(new MappedChar(new TextSpan(spanStart + i, 2)));
                i++;
                continue;
            }

            if (decodeBraces && (current == '{' || current == '}') &&
                i + 1 < source.Length &&
                source[i + 1] == current)
            {
                builder.Append(current);
                chars.Add(new MappedChar(new TextSpan(spanStart + i, 2)));
                i++;
                continue;
            }

            builder.Append(current);
            chars.Add(new MappedChar(new TextSpan(spanStart + i, 1)));
        }

        value = builder.ToString();
        map = chars.ToArray();
        return true;
    }

    private static bool TryReadInterpolatedEscape(
        string source,
        ref int index,
        out string value)
    {
        value = string.Empty;
        if (index >= source.Length)
        {
            return false;
        }

        var c = source[index++];
        switch (c)
        {
            case '\'':
                value = "'";
                return true;
            case '"':
                value = "\"";
                return true;
            case '\\':
                value = "\\";
                return true;
            case '0':
                value = "\0";
                return true;
            case 'a':
                value = "\a";
                return true;
            case 'b':
                value = "\b";
                return true;
            case 'e':
                value = "\x1B";
                return true;
            case 'f':
                value = "\f";
                return true;
            case 'n':
                value = "\n";
                return true;
            case 'r':
                value = "\r";
                return true;
            case 't':
                value = "\t";
                return true;
            case 'v':
                value = "\v";
                return true;
            case 'x':
                return TryReadHexEscape(source, ref index, 1, 4, out value);
            case 'u':
                return TryReadHexEscape(source, ref index, 4, 4, out value);
            case 'U':
                if (!TryReadHexCode(source, ref index, 8, 8, out var code) ||
                    code > 0x10FFFF)
                {
                    return false;
                }

                try
                {
                    value = char.ConvertFromUtf32(code);
                    return true;
                }
                catch (ArgumentOutOfRangeException)
                {
                    return false;
                }
            default:
                return false;
        }
    }

    private static bool TryReadHexEscape(
        string source,
        ref int index,
        int minimumDigits,
        int maximumDigits,
        out string value)
    {
        value = string.Empty;
        if (!TryReadHexCode(source, ref index, minimumDigits, maximumDigits, out var code))
        {
            return false;
        }

        value = ((char)code).ToString();
        return true;
    }

    private static bool TryReadHexCode(
        string source,
        ref int index,
        int minimumDigits,
        int maximumDigits,
        out int value)
    {
        var start = index;
        value = ReadHex(source, ref index, maximumDigits);
        return index - start >= minimumDigits;
    }

    private static bool IsVerbatimInterpolated(InterpolatedStringExpressionSyntax interpolated)
    {
        return interpolated.StringStartToken.Text.IndexOf('@') >= 0;
    }

    private static bool IsRawInterpolated(InterpolatedStringExpressionSyntax interpolated)
    {
        var source = interpolated.StringStartToken.Text;
        var quoteCount = 0;
        for (var i = 0; i < source.Length; i++)
        {
            if (source[i] == '"')
            {
                quoteCount++;
            }
        }

        return quoteCount >= 3;
    }

    private static int CountDollarSigns(string source)
    {
        var count = 0;
        for (var i = 0; i < source.Length; i++)
        {
            if (source[i] == '$')
            {
                count++;
            }
        }

        return count;
    }

    private static bool IsVerbatim(string source)
    {
        return source.Length >= 2 && source[0] == '@' && source[1] == '"';
    }

    private static bool IsRaw(string source)
    {
        return source.StartsWith("\"\"\"", StringComparison.Ordinal);
    }

    private static MappedChar[] MapRegular(string source, int spanStart, string value)
    {
        var map = new MappedChar[value.Length];
        var logical = 0;
        var i = 0;
        if (i < source.Length && source[i] == '"')
        {
            i++;
        }

        while (i < source.Length && logical < value.Length)
        {
            if (source[i] == '"' && i == source.Length - 1)
            {
                break;
            }

            if (source[i] == '\\' && i + 1 < source.Length)
            {
                var escapeStart = i;
                i++;
                var logicalChars = ReadEscape(source, ref i);
                var span = new TextSpan(spanStart + escapeStart, i - escapeStart);
                for (var n = 0; n < logicalChars && logical < value.Length; n++)
                {
                    map[logical++] = new MappedChar(span);
                }

                continue;
            }

            map[logical++] = new MappedChar(new TextSpan(spanStart + i, 1));
            i++;
        }

        return map;
    }

    private static int ReadEscape(string source, ref int i)
    {
        var c = source[i];
        i++;
        switch (c)
        {
            case 'x':
            case 'u':
                ReadHex(source, ref i, 4);
                return 1;
            case 'U':
                return ReadHex(source, ref i, 8) > 0xFFFF ? 2 : 1;
            default:
                return 1;
        }
    }

    // The compiler rejects malformed escapes; mapping only consumes the hex digits that are present.
    private static int ReadHex(string source, ref int i, int max)
    {
        var value = 0;
        var taken = 0;
        while (taken < max && i < source.Length && IsHex(source[i]))
        {
            value = (value << 4) + HexValue(source[i]);
            i++;
            taken++;
        }

        return value;
    }

    private static bool IsHex(char c)
    {
        return (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
    }

    private static int HexValue(char c)
    {
        if (c >= '0' && c <= '9')
        {
            return c - '0';
        }

        if (c >= 'a' && c <= 'f')
        {
            return c - 'a' + 10;
        }

        return c - 'A' + 10;
    }

    private static MappedChar[] MapVerbatim(string source, int spanStart, string value)
    {
        var map = new MappedChar[value.Length];
        var i = 2;
        var logical = 0;
        while (i < source.Length && logical < value.Length)
        {
            if (source[i] == '"')
            {
                map[logical++] = new MappedChar(new TextSpan(spanStart + i, 2));
                i += 2;
                continue;
            }

            map[logical++] = new MappedChar(new TextSpan(spanStart + i, 1));
            i++;
        }

        return map;
    }

    private static bool TryMapRaw(string source, int spanStart, string value, out MappedChar[] map)
    {
        var i = 0;
        while (i < source.Length && source[i] == '$')
        {
            i++;
        }

        var quoteCount = 0;
        while (i < source.Length && source[i] == '"')
        {
            quoteCount++;
            i++;
        }

        if (quoteCount < 3)
        {
            map = Array.Empty<MappedChar>();
            return false;
        }

        // Only whitespace may follow the opening quotes of a multiline raw string.
        var firstLineEnd = i;
        while (firstLineEnd < source.Length && source[firstLineEnd] is (' ' or '\t'))
        {
            firstLineEnd++;
        }

        var multiline = TryReadNewLine(source, ref firstLineEnd);
        if (!multiline)
        {
            return TryMapSingleLineRaw(source, spanStart, value, quoteCount, i, out map);
        }

        i = firstLineEnd;

        var closingQuoteStart = source.Length - quoteCount;
        if (closingQuoteStart < i)
        {
            map = Array.Empty<MappedChar>();
            return false;
        }

        // The closing line starts after a newline, at the latest the one that ends the opening line.
        var contentEnd = FindLineStart(source, closingQuoteStart) - 1;
        if (source[contentEnd] == '\n' && source[contentEnd - 1] == '\r')
        {
            contentEnd--;
        }

        if (contentEnd < i)
        {
            map = Array.Empty<MappedChar>();
            return value.Length == 0;
        }

        return TryMapMultilineRawContent(source, spanStart, i, contentEnd, value, out map);
    }

    private static bool TryMapSingleLineRaw(
        string source,
        int spanStart,
        string value,
        int quoteCount,
        int contentStart,
        out MappedChar[] map)
    {
        var contentEnd = source.Length - quoteCount;
        if (contentStart + value.Length != contentEnd)
        {
            map = Array.Empty<MappedChar>();
            return false;
        }

        map = new MappedChar[value.Length];
        for (var logical = 0; logical < value.Length; logical++)
        {
            var sourceIndex = contentStart + logical;
            if (source[sourceIndex] != value[logical])
            {
                return false;
            }

            map[logical] = new MappedChar(new TextSpan(spanStart + sourceIndex, 1));
        }

        return true;
    }

    private static bool TryMapMultilineRawContent(
        string source,
        int spanStart,
        int contentStart,
        int contentEnd,
        string value,
        out MappedChar[] map)
    {
        map = new MappedChar[value.Length];
        var sourceIndex = contentStart;
        var logicalIndex = 0;

        while (true)
        {
            var sourceLineEnd = FindNewLineStart(source, sourceIndex, contentEnd);
            var logicalLineEnd = FindNewLineStart(value, logicalIndex, value.Length);
            var sourceLineLength = sourceLineEnd - sourceIndex;
            var logicalLineLength = logicalLineEnd - logicalIndex;
            var indentationLength = sourceLineLength - logicalLineLength;
            if (indentationLength < 0)
            {
                return false;
            }

            var mappedLineStart = sourceIndex + indentationLength;
            for (var i = 0; i < logicalLineLength; i++)
            {
                if (source[mappedLineStart + i] != value[logicalIndex + i])
                {
                    return false;
                }

                map[logicalIndex + i] = new MappedChar(new TextSpan(spanStart + mappedLineStart + i, 1));
            }

            sourceIndex = sourceLineEnd;
            logicalIndex = logicalLineEnd;
            if (sourceIndex == contentEnd || logicalIndex == value.Length)
            {
                return sourceIndex == contentEnd && logicalIndex == value.Length;
            }

            var sourceNewLineLength = ReadNewLineLength(source, sourceIndex, contentEnd);
            var logicalNewLineLength = ReadNewLineLength(value, logicalIndex, value.Length);
            var newLineSpan = new TextSpan(spanStart + sourceIndex, sourceNewLineLength);
            for (var i = 0; i < logicalNewLineLength; i++)
            {
                map[logicalIndex + i] = new MappedChar(newLineSpan);
            }

            sourceIndex += sourceNewLineLength;
            logicalIndex += logicalNewLineLength;
        }
    }

    private static bool TryReadNewLine(string text, ref int index)
    {
        var length = ReadNewLineLength(text, index, text.Length);
        index += length;
        return length > 0;
    }

    private static int ReadNewLineLength(string text, int index, int end)
    {
        if (index >= end)
        {
            return 0;
        }

        if (text[index] == '\r')
        {
            return index + 1 < end && text[index + 1] == '\n' ? 2 : 1;
        }

        return text[index] == '\n' ? 1 : 0;
    }

    private static int FindLineStart(string text, int index)
    {
        while (index > 0 && text[index - 1] != '\r' && text[index - 1] != '\n')
        {
            index--;
        }

        return index;
    }

    private static int FindNewLineStart(string text, int start, int end)
    {
        while (start < end && text[start] != '\r' && text[start] != '\n')
        {
            start++;
        }

        return start;
    }
}
