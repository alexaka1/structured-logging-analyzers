using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Alexaka1.Analyzers.StructuredLogging.CodeFixes;

internal static class TemplateTextRemoval
{
    /// <summary>
    /// Creates the edit that deletes template text, unless the text spans several tokens or the
    /// characters around it would combine into something else.
    /// </summary>
    public static bool TryCreate(SyntaxNode root, TextSpan span, out TextChange change)
    {
        change = new TextChange(span, string.Empty);
        var token = root.FindToken(span.Start);
        if (!token.Span.Contains(span))
        {
            return false;
        }

        var literal = token.Parent?.Parent is InterpolatedStringExpressionSyntax interpolated
            ? interpolated.Span
            : token.Span;
        var text = root.SyntaxTree.GetText();
        var contentStart = literal.Start;
        var isVerbatim = false;
        while (text[contentStart] is '$' or '@')
        {
            isVerbatim |= text[contentStart] == '@';
            contentStart++;
        }

        var quotes = CountQuotes(text, contentStart, literal.End);
        if (isVerbatim || quotes < 3)
        {
            return !ExtendsHexEscape(text, span);
        }

        var content = TextSpan.FromBounds(contentStart + quotes, literal.End - quotes);
        if (span == content)
        {
            change = new TextChange(literal, "\"\"");
            return true;
        }

        // In a raw string, quotes must not join each other into a delimiter, or join the delimiter itself.
        var before = span.Start;
        while (before > content.Start && text[before - 1] == '"')
        {
            before--;
        }

        var after = span.End + CountQuotes(text, span.End, content.End);
        var joined = span.Start - before + after - span.End;
        return joined == 0 || (joined < quotes && before > content.Start && after < content.End);
    }

    private static int CountQuotes(SourceText text, int start, int end)
    {
        var position = start;
        while (position < end && text[position] == '"')
        {
            position++;
        }

        return position - start;
    }

    // `\x` takes up to four digits, so removing the hole in `\x1{Ex}a` would create `\x1a`.
    private static bool ExtendsHexEscape(SourceText text, TextSpan span)
    {
        if (!Uri.IsHexDigit(text[span.End]))
        {
            return false;
        }

        var position = span.Start;
        while (position > 0 && span.Start - position < 4 && Uri.IsHexDigit(text[position - 1]))
        {
            position--;
        }

        return position < span.Start && position > 1 && text[position - 1] == 'x' && text[position - 2] == '\\';
    }
}
