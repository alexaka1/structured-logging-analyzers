using Alexaka1.Analyzers.StructuredLogging.Parsing;

using Xunit;

namespace Alexaka1.Analyzers.StructuredLogging.Tests;

public sealed class MessageTemplateParserTests
{
    [Fact]
    public void Empty_is_empty()
    {
        var parsed = MessageTemplateParser.Parse(string.Empty, TemplateDialect.Serilog);
        Assert.Empty(parsed.Properties);
        Assert.Null(parsed.NamedProperties);
        Assert.Null(parsed.PositionalProperties);
    }

    [Fact]
    public void Text_only_has_no_holes()
    {
        var parsed = MessageTemplateParser.Parse("hello world", TemplateDialect.Serilog);
        Assert.Empty(parsed.Properties);
        Assert.Same(ParsedTemplate.Empty, parsed);
    }

    [Fact]
    public void Simple_named_hole()
    {
        var parsed = MessageTemplateParser.Parse("Hello {Name}", TemplateDialect.Serilog);
        Assert.NotNull(parsed.NamedProperties);
        Assert.Null(parsed.PositionalProperties);
        var hole = Assert.Single(parsed.NamedProperties!);
        Assert.Equal("Name", hole.PropertyName);
        Assert.Equal(DestructuringKind.Default, hole.Destructuring);
        Assert.Equal(6, hole.StartIndex);
        Assert.Equal("{Name}".Length, hole.Length);
        Assert.False(hole.IsPositional);
    }

    [Fact]
    public void Destructure_and_stringify_hints()
    {
        var parsed = MessageTemplateParser.Parse("{@User} {$User}", TemplateDialect.Serilog);
        Assert.Equal(DestructuringKind.Destructure, parsed.NamedProperties![0].Destructuring);
        Assert.Equal(DestructuringKind.Stringify, parsed.NamedProperties[1].Destructuring);
        Assert.Equal("User", parsed.NamedProperties[0].PropertyName);
        Assert.Equal(2, parsed.NamedProperties[0].NameStartIndex);
        Assert.Equal(10, parsed.NamedProperties[1].NameStartIndex);
    }

    [Fact]
    public void Format_and_alignment()
    {
        var parsed = MessageTemplateParser.Parse("{Value,10:N2}", TemplateDialect.Serilog);
        var hole = Assert.Single(parsed.NamedProperties!);
        Assert.Equal("Value", hole.PropertyName);
        Assert.Equal("10", hole.Alignment);
        Assert.Equal("N2", hole.Format);
    }

    [Theory]
    [InlineData("{Value:}", null)]
    [InlineData("{Value,10:}", "10")]
    public void Empty_format_keeps_the_hole(string template, string? alignment)
    {
        var parsed = MessageTemplateParser.Parse(template, TemplateDialect.Serilog);
        var hole = Assert.Single(parsed.NamedProperties!);
        Assert.Equal("Value", hole.PropertyName);
        Assert.Equal(alignment, hole.Alignment);
        Assert.Null(hole.Format);
    }

    [Fact]
    public void Escaped_braces_are_not_holes()
    {
        var parsed = MessageTemplateParser.Parse("Use {{Name}} as text", TemplateDialect.Serilog);
        Assert.Empty(parsed.Properties);
    }

    [Fact]
    public void Triple_braces_contain_a_hole()
    {
        var parsed = MessageTemplateParser.Parse("{{{Name}}}", TemplateDialect.Serilog);
        var hole = Assert.Single(parsed.NamedProperties!);
        Assert.Equal("Name", hole.PropertyName);
        Assert.Equal(2, hole.StartIndex);
    }

    [Fact]
    public void Escaped_closing_braces_after_a_hole_are_text()
    {
        var parsed = MessageTemplateParser.Parse("{Name}}}", TemplateDialect.Serilog);
        var hole = Assert.Single(parsed.NamedProperties!);
        Assert.Equal("Name", hole.PropertyName);
    }

    [Fact]
    public void Positional_only_template()
    {
        var parsed = MessageTemplateParser.Parse("{0} {1}", TemplateDialect.Serilog);
        Assert.Null(parsed.NamedProperties);
        Assert.NotNull(parsed.PositionalProperties);
        Assert.Equal(2, parsed.PositionalProperties!.Length);
        Assert.False(parsed.IsMixed);
    }

    [Fact]
    public void Mixed_template_is_named()
    {
        var parsed = MessageTemplateParser.Parse("{0} {Name}", TemplateDialect.Serilog);
        Assert.NotNull(parsed.NamedProperties);
        Assert.Null(parsed.PositionalProperties);
        Assert.True(parsed.IsMixed);
        Assert.Equal(2, parsed.NamedProperties!.Length);
    }

    [Fact]
    public void Space_and_dot_names()
    {
        var parsed = MessageTemplateParser.Parse("{My Property} {My.Property}", TemplateDialect.Serilog);
        Assert.Equal("My Property", parsed.NamedProperties![0].PropertyName);
        Assert.Equal("My.Property", parsed.NamedProperties[1].PropertyName);
    }

    [Fact]
    public void Malformed_holes_are_text()
    {
        Assert.Empty(MessageTemplateParser.Parse("{", TemplateDialect.Serilog).Properties);
        Assert.Empty(MessageTemplateParser.Parse("{}", TemplateDialect.Serilog).Properties);
        Assert.Empty(MessageTemplateParser.Parse("{@}", TemplateDialect.Serilog).Properties);
        Assert.Empty(MessageTemplateParser.Parse("{Name", TemplateDialect.Serilog).Properties);
        Assert.Empty(MessageTemplateParser.Parse("{Name,}", TemplateDialect.Serilog).Properties);
        Assert.Empty(MessageTemplateParser.Parse("{Name,+1}", TemplateDialect.Serilog).Properties);
        Assert.Empty(MessageTemplateParser.Parse("{Name,1-}", TemplateDialect.Serilog).Properties);
        Assert.Empty(MessageTemplateParser.Parse("{Value,10,2}", TemplateDialect.Serilog).Properties);
        Assert.Empty(MessageTemplateParser.Parse("{Bad {Good", TemplateDialect.Serilog).Properties);
    }

    [Fact]
    public void Unclosed_brace_does_not_throw()
    {
        var parsed = MessageTemplateParser.Parse("Hello {Name", TemplateDialect.Serilog);
        Assert.Empty(parsed.Properties);
    }

    [Fact]
    public void Duplicate_names_are_preserved()
    {
        var parsed = MessageTemplateParser.Parse("{Test} {Test}", TemplateDialect.Serilog);
        Assert.Equal(2, parsed.NamedProperties!.Length);
        Assert.Equal("Test", parsed.NamedProperties[0].PropertyName);
        Assert.Equal("Test", parsed.NamedProperties[1].PropertyName);
    }

    [Theory]
    [InlineData("{Bad,} {Good}", 7)]
    [InlineData("{@} {Good}", 4)]
    [InlineData("{} {Good}", 3)]
    public void Malformed_hole_does_not_hide_a_later_valid_hole(string template, int holeStart)
    {
        var parsed = MessageTemplateParser.Parse(template, TemplateDialect.Serilog);
        var hole = Assert.Single(parsed.NamedProperties!);
        Assert.Equal("Good", hole.PropertyName);
        Assert.Equal("{Good}".Length, hole.Length);
        Assert.Equal(holeStart, hole.StartIndex);
        Assert.Equal(holeStart + 1, hole.NameStartIndex);
        Assert.Equal(4, hole.NameLength);
    }

    // Serilog, NLog, and Microsoft.Extensions.Logging print all of these as text.
    [Theory]
    [InlineData("{Bad {Good}}")]
    [InlineData("{Bad {Good}")]
    [InlineData("{ {Good}")]
    [InlineData("{\"id\": {Id}")]
    public void Malformed_hole_is_text_through_its_closing_brace(string template)
    {
        Assert.Empty(MessageTemplateParser.Parse(template, TemplateDialect.Serilog).Properties);
    }

    [Theory]
    [InlineData("{Id, 5}", 1)]
    [InlineData("{Id,  }", 0)]
    public void Microsoft_and_NLog_accept_spaces_around_an_alignment(string template, int holes)
    {
        Assert.Equal(holes, MessageTemplateParser.Parse(template, TemplateDialect.MicrosoftOrNLog).Properties.Length);
        Assert.Empty(MessageTemplateParser.Parse(template, TemplateDialect.Serilog).Properties);
    }

    [Fact]
    public void Dialect_decides_which_names_bind_arguments()
    {
        const string template = "{user id} {user-id} {Id}";

        Assert.Equal([false, true],
            MessageTemplateParser.Parse(template, TemplateDialect.Serilog).Properties.Select(h => h.BindsArgument));
        Assert.Equal(
            [true, true, true],
            MessageTemplateParser.Parse(template, TemplateDialect.MicrosoftOrNLog).Properties
                .Select(h => h.BindsArgument));
    }

    [Fact]
    public void Adjacent_malformed_hole_does_not_hide_neighbors()
    {
        var parsed = MessageTemplateParser.Parse("{Good}{Bad,}{Also}", TemplateDialect.Serilog);
        Assert.Equal(2, parsed.NamedProperties!.Length);
        Assert.Equal("Good", parsed.NamedProperties[0].PropertyName);
        Assert.Equal(0, parsed.NamedProperties[0].StartIndex);
        Assert.Equal("Also", parsed.NamedProperties[1].PropertyName);
        Assert.Equal(12, parsed.NamedProperties[1].StartIndex);
    }

    [Theory]
    [InlineData("{Value:{Good}}", "Value", "{Good")]
    [InlineData("{Bad: {Good}}", "Bad", " {Good")]
    [InlineData("{Timestamp:HH:mm:ss}", "Timestamp", "HH:mm:ss")]
    [InlineData("{Value:#,0}", "Value", "#,0")]
    [InlineData("{Value:#,##0}", "Value", "#,##0")]
    [InlineData("{Value:€°∑}", "Value", "€°∑")]
    public void Format_is_text_after_the_first_colon(string template, string name, string format)
    {
        var parsed = MessageTemplateParser.Parse(template, TemplateDialect.Serilog);
        var hole = Assert.Single(parsed.NamedProperties!);
        Assert.Equal(name, hole.PropertyName);
        Assert.Equal(format, hole.Format);
    }

    [Theory]
    [InlineData("{Value,0}", "0")]
    [InlineData("{Value,-0}", "-0")]
    [InlineData("{Value,-10}", "-10")]
    [InlineData("{Value,999999999999999999999999999999}", "999999999999999999999999999999")]
    public void Alignment_follows_the_public_digit_grammar(string template, string expected)
    {
        var parsed = MessageTemplateParser.Parse(template, TemplateDialect.Serilog);
        var hole = Assert.Single(parsed.NamedProperties!);
        Assert.Equal(expected, hole.Alignment);
    }

    [Fact]
    public void Hint_alignment_and_format_can_combine()
    {
        var named = MessageTemplateParser.Parse("{@User,10:N2}", TemplateDialect.Serilog);
        var hole = Assert.Single(named.NamedProperties!);
        Assert.Equal("User", hole.PropertyName);
        Assert.Equal(DestructuringKind.Destructure, hole.Destructuring);
        Assert.Equal("10", hole.Alignment);
        Assert.Equal("N2", hole.Format);
        Assert.Equal(2, hole.NameStartIndex);

        var positional = MessageTemplateParser.Parse("{0,-5:N2}", TemplateDialect.Serilog);
        var pos = Assert.Single(positional.PositionalProperties!);
        Assert.Equal("0", pos.PropertyName);
        Assert.True(pos.IsPositional);
        Assert.Equal("-5", pos.Alignment);
        Assert.Equal("N2", pos.Format);
    }

    [Theory]
    [InlineData("{ Name}", " Name")]
    [InlineData("{Name }", "Name ")]
    [InlineData("{ 0}", " 0")]
    public void Space_padded_names_stay_named(string template, string name)
    {
        var parsed = MessageTemplateParser.Parse(template, TemplateDialect.Serilog);
        var hole = Assert.Single(parsed.NamedProperties!);
        Assert.Equal(name, hole.PropertyName);
        Assert.False(hole.IsPositional);
    }

    [Fact]
    public void Leading_zeros_are_positional()
    {
        var parsed = MessageTemplateParser.Parse("{00}", TemplateDialect.Serilog);
        var hole = Assert.Single(parsed.PositionalProperties!);
        Assert.Equal("00", hole.PropertyName);
        Assert.True(hole.IsPositional);
    }

    [Fact]
    public void Overflow_index_is_named()
    {
        var parsed = MessageTemplateParser.Parse("{999999999999}", TemplateDialect.Serilog);
        var hole = Assert.Single(parsed.NamedProperties!);
        Assert.Equal("999999999999", hole.PropertyName);
        Assert.False(hole.IsPositional);
    }

    [Theory]
    [InlineData("{Café}", "Café")]
    [InlineData("{名前}", "名前")]
    public void Letter_names_include_non_ascii(string template, string name)
    {
        var parsed = MessageTemplateParser.Parse(template, TemplateDialect.Serilog);
        var hole = Assert.Single(parsed.NamedProperties!);
        Assert.Equal(name, hole.PropertyName);
    }
}
