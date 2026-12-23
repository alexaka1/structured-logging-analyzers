using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

using Alexaka1.Analyzers.StructuredLogging.Mapping;

using Xunit;

namespace Alexaka1.Analyzers.StructuredLogging.Tests;

public sealed class LiteralSpanMapperTests
{
    [Fact]
    public void Regular_string_maps_hole()
    {
        var map = Map("class C { string S = \"Hello {Name}\"; }");
        var start = map.Value.IndexOf("{Name}", StringComparison.Ordinal);
        var span = map.TryGetSpan(start, "{Name}".Length);
        Assert.NotNull(span);
        var source = map.Expression.SyntaxTree.GetText(TestContext.Current.CancellationToken).ToString(span.Value);
        Assert.Equal("{Name}", source);
    }

    [Fact]
    public void Escaped_newline_does_not_use_raw_offsets()
    {
        var map = Map("class C { string S = \"Escaped \\r\\n {Name}\"; }");
        var start = map.Value.IndexOf("{Name}", StringComparison.Ordinal);
        var span = map.TryGetSpan(start, "{Name}".Length);
        Assert.NotNull(span);
        var source = map.Expression.SyntaxTree.GetText(TestContext.Current.CancellationToken).ToString(span.Value);
        Assert.Equal("{Name}", source);
    }

    [Fact]
    public void Verbatim_string_maps_hole()
    {
        var map = Map("class C { string S = @\"Hello {Name}\"; }");
        var start = map.Value.IndexOf("{Name}", StringComparison.Ordinal);
        var span = map.TryGetSpan(start, "{Name}".Length);
        var source = map.Expression.SyntaxTree.GetText(TestContext.Current.CancellationToken).ToString(span!.Value);
        Assert.Equal("{Name}", source);
    }

    [Fact]
    public void Concatenation_maps_second_fragment()
    {
        var map = Map("class C { string S = \"Test\" + \" {Name} prop\"; }");
        var start = map.Value.IndexOf("{Name}", StringComparison.Ordinal);
        var span = map.TryGetSpan(start, "{Name}".Length);
        var source = map.Expression.SyntaxTree.GetText(TestContext.Current.CancellationToken).ToString(span!.Value);
        Assert.Equal("{Name}", source);
    }

    [Fact]
    public void Raw_string_maps_hole()
    {
        var map = Map("class C { string S = \"\"\"Hello {Name}\"\"\"; }");
        var start = map.Value.IndexOf("{Name}", StringComparison.Ordinal);
        var span = map.TryGetSpan(start, "{Name}".Length);
        var source = map.Expression.SyntaxTree.GetText(TestContext.Current.CancellationToken).ToString(span!.Value);
        Assert.Equal("{Name}", source);
    }

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    [InlineData("\r")]
    public void Multiline_raw_string_maps_indented_hole(string newLine)
    {
        var source = /*lang=csharp*/ """"
                                     class C
                                     {
                                         string S = """
                                             Hello
                                               {Name}
                                             """;
                                     }
                                     """".Replace("\n", newLine, StringComparison.Ordinal);
        var map = Map(source);
        var start = map.Value.IndexOf("{Name}", StringComparison.Ordinal);
        var span = map.TryGetSpan(start, "{Name}".Length);
        Assert.NotNull(span);
        var mappedSource = map.Expression.SyntaxTree.GetText(TestContext.Current.CancellationToken)
            .ToString(span.Value);
        Assert.Equal("{Name}", mappedSource);
    }

    [Fact]
    public void Multiline_raw_string_maps_hole_on_first_content_line()
    {
        var source = /*lang=csharp*/ """"
                                     class C
                                     {
                                         string S = """
                                             {Name}
                                             """;
                                     }
                                     """";
        AssertMappedHole(source, "{Name}");
    }

    [Fact]
    public void Extra_quote_raw_string_maps_hole()
    {
        var source = /*lang=csharp*/ """""
                                     class C
                                     {
                                         string S = """"
                                             Hello {Name}
                                             """";
                                     }
                                     """"";
        AssertMappedHole(source, "{Name}");
    }

    [Fact]
    public void Regular_string_maps_unicode_escaped_braces()
    {
        var map = Map("class C { string S = \"\\u007BName\\u007D\"; }");
        Assert.Equal("{Name}", map.Value);
        var start = map.Value.IndexOf("{Name}", StringComparison.Ordinal);
        var span = map.TryGetSpan(start, "{Name}".Length);
        Assert.NotNull(span);
        var source = map.Expression.SyntaxTree.GetText(TestContext.Current.CancellationToken).ToString(span.Value);
        Assert.Equal("\\u007BName\\u007D", source);
    }

    [Fact]
    public void Concatenation_maps_hole_split_across_fragments()
    {
        var map = Map("class C { string S = \"Hel{\" + \"Name}\"; }");
        var start = map.Value.IndexOf("{Name}", StringComparison.Ordinal);
        Assert.Equal("{Name}", map.Value.Substring(start, "{Name}".Length));
        var text = map.Expression.SyntaxTree.GetText(TestContext.Current.CancellationToken);
        var openSpan = map.TryGetSpan(start, 1);
        var closeSpan = map.TryGetSpan(start + "{Name}".Length - 1, 1);
        Assert.NotNull(openSpan);
        Assert.NotNull(closeSpan);
        Assert.Equal("{", text.ToString(openSpan.Value));
        Assert.Equal("}", text.ToString(closeSpan.Value));
    }

    [Theory]
    [InlineData("\"plain {Name}\"")]
    [InlineData("\"\"")]
    [InlineData("@\"plain {Name}\"")]
    [InlineData("@\"say \"\"{Name}\"\" and \"\"\"\" twice\"")]
    [InlineData("\"\\t{Name}\\\\ \\\"quoted\\\" \\0\\a\\b\\f\\n\\r\\v\\'\"")]
    [InlineData("\"\\u007bName\\u007D \\u00aF\"")]
    [InlineData("\"\\x7bName\\x7D \\x1 \\xaf \\xAFg \\x007Bb\"")]
    [InlineData("\"\\U0000007BName} \\U0001F600 \\U0000FFFF \\U00010000 \\U0010FFFF {B}\"")]
    [InlineData("\"\"\"plain \"{Name}\" quoted\"\"\"")]
    [InlineData("\"\"\"\"a \"\"\" b {Name}\"\"\"\"")]
    public void Every_character_maps_to_the_source_that_spells_it(string literal)
    {
        var map = Map("class C { string S = " + literal + "; }");
        var text = map.Expression.SyntaxTree.GetText(TestContext.Current.CancellationToken);
        var token = ((LiteralExpressionSyntax)map.Expression).Token;
        Assert.Equal(token.ValueText, map.Value);

        var previousEnd = -1;
        for (var i = 0; i < map.Value.Length; i++)
        {
            // Both halves of a surrogate pair written as one \U escape share that escape's span.
            var isLowHalf = char.IsLowSurrogate(map.Value[i]);
            var length = char.IsHighSurrogate(map.Value[i]) ? 2 : 1;
            var span = map.TryGetSpan(i, length);
            Assert.NotNull(span);
            Assert.Equal(span.Value.Start, map.TryGetSourceStart(i));
            if (isLowHalf)
            {
                Assert.Equal(map.TryGetSpan(i - 1, 1), span);
                continue;
            }

            if (previousEnd >= 0)
            {
                Assert.Equal(previousEnd, span.Value.Start);
            }

            previousEnd = span.Value.End;
            var spelling = text.ToString(span.Value);
            var decoded = literal.StartsWith("\"\"\"", StringComparison.Ordinal)
                ? spelling
                : SyntaxFactory.ParseToken((literal[0] == '@' ? "@\"" : "\"") + spelling + "\"").ValueText;
            Assert.Equal(map.Value.Substring(i, length), decoded);
        }

        Assert.Null(map.TryGetSpan(-1, 1));
        Assert.Null(map.TryGetSpan(0, 0));
        Assert.Null(map.TryGetSpan(map.Value.Length, 1));
        Assert.Null(map.TryGetSourceStart(-1));
        Assert.Null(map.TryGetSourceStart(map.Value.Length));
    }

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    [InlineData("\r")]
    public void Every_character_of_a_multiline_raw_string_skips_the_indentation(string newLine)
    {
        var literal = "\"\"\"  \n    first {A}\n\n      second {B}\n    \n    \"third\" {C}\n    \"\"\"";
        var map = Map(("class C { string S = " + literal + "; }").Replace("\n", newLine, StringComparison.Ordinal));
        var text = map.Expression.SyntaxTree.GetText(TestContext.Current.CancellationToken);
        Assert.Equal(
            "first {A}\n\n  second {B}\n\n\"third\" {C}".Replace("\n", newLine, StringComparison.Ordinal),
            map.Value);

        for (var i = 0; i < map.Value.Length; i++)
        {
            var span = map.TryGetSpan(i, 1);
            Assert.NotNull(span);
            var expected = map.Value[i] is '\r' or '\n' ? newLine : map.Value[i].ToString();
            Assert.Equal(expected, text.ToString(span.Value));
        }
    }

    private static TemplateSourceMap Map(string source)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var tree = CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.Latest));
        var compilation = CSharpCompilation.Create(
            "MapTests",
            new[] { tree },
            new[] { MetadataReference.CreateFromFile(typeof(object).Assembly.Location) },
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var model = compilation.GetSemanticModel(tree);
        var root = tree.GetRoot(cancellationToken);
        ExpressionSyntax expression = root.DescendantNodes().OfType<BinaryExpressionSyntax>().FirstOrDefault()
                                      ?? (ExpressionSyntax)root.DescendantNodes().OfType<LiteralExpressionSyntax>()
                                          .First();
        Assert.True(LiteralSpanMapper.TryMap(model, expression, cancellationToken, out var map));
        return map;
    }

    private static void AssertMappedHole(string source, string hole)
    {
        var map = Map(source);
        var start = map.Value.IndexOf(hole, StringComparison.Ordinal);
        var span = map.TryGetSpan(start, hole.Length);
        Assert.NotNull(span);
        var mappedSource = map.Expression.SyntaxTree.GetText(TestContext.Current.CancellationToken)
            .ToString(span.Value);
        Assert.Equal(hole, mappedSource);
    }
}
