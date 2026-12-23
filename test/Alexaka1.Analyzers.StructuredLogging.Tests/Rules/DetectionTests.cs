using Alexaka1.Analyzers.StructuredLogging.Tests.Infrastructure;

using Xunit;

namespace Alexaka1.Analyzers.StructuredLogging.Tests.Rules;

public sealed class DetectionTests
{
    private static Task VerifyStatementAsync(string statement, string? editorConfig = null) =>
        AnalyzerTestHost.VerifyAsync(
            $$"""
              using System;
              using System.Collections;
              using System.Collections.Generic;
              using Microsoft.Extensions.Logging;
              using Serilog;
              using Serilog.Context;
              class User { public int Id { get; set; } }
              class Node : IEnumerable<Node>
              {
                  public IEnumerator<Node> GetEnumerator() => throw null!;
                  IEnumerator IEnumerable.GetEnumerator() => throw null!;
              }
              class C
              {
                  void M(ILogger<C> mel, NLog.Logger nlog, NLog.ILogger inlog, Exception ex, User user, int id, string text)
                  {
                      {{statement}}
                  }
              }
              """,
            editorConfig,
            requireSuccessfulCompilation: true);

    [Theory]
    [InlineData("mel.LogError(ex, null);")]
    [InlineData("mel.LogError(ex, default(string));")]
    [InlineData("mel.LogError(ex, string.Empty);")]
    [InlineData("mel.LogError(ex, {|AASL0007:text|});")]
    public Task Missing_message_is_constant(string statement) => VerifyStatementAsync(statement);

    [Theory]
    [InlineData("""Log.Information("{|AASL0002:{A}|}", new List<List<User>>());""")]
    [InlineData("""Log.Information("{A}", new Dictionary<string, List<int>>());""")]
    [InlineData("""Log.Information("{A}", new List<List<int>>());""")]
    [InlineData("""Log.Information("{A}", new List<int>[0]);""")]
    [InlineData("""Log.Information("{|AASL0002:{A}|}", (new object[] { user }));""")]
    [InlineData("""Log.Information("{A}", new Node());""")]
    [InlineData("""Log.Information("{A}", typeof(User).GetMethod("ToString"));""")]
    public Task Collections_are_classified_by_their_innermost_values(string statement) =>
        VerifyStatementAsync(statement);

    // Serilog prints `{Not A Hole}` as text, so the value belongs to the next hole.
    [Fact]
    public Task Serilog_text_holes_do_not_consume_arguments() => VerifyStatementAsync(
        """Log.Information("{|AASL0009:{Not A Hole}|} {|AASL0002:{Payload}|}", user);""");

    [Fact]
    public Task Serilog_text_holes_do_not_hide_positional_ones() => VerifyStatementAsync(
        """Log.Information("{|AASL0009:{Not A Hole}|} {|AASL0008:{0}|}", id);""");

    [Theory]
    [InlineData("snake_case")]
    [InlineData("pascal_case")]
    public Task Reserved_source_context_name_is_accepted(string style) => VerifyStatementAsync(
        """LogContext.PushProperty("SourceContext", "My.Type");""",
        $"dotnet_code_quality.AASL.property_naming = {style}");

    [Fact]
    public Task Reserved_source_context_name_is_not_suggested() =>
        VerifyStatementAsync("""LogContext.PushProperty("source_context", text);""");

    // NLog accepts `{Elapsed (ms)}`, which this parser does not, so the values cannot be matched to holes.
    [Fact]
    public Task Values_are_not_matched_after_an_unrecognized_hole() => VerifyStatementAsync(
        """nlog.Info("{Elapsed (ms)} {@User} {Status}", id, user, 200);""");

    [Fact]
    public Task Hyphenated_names_are_holes_in_nlog() => VerifyStatementAsync(
        """nlog.Info("{|AASL0009:{user-id}|} {|AASL0002:{User}|} {Count}", id, user, 5);""");

    [Theory]
    [InlineData("""Log.Information("Loading.." + ".");""")]
    [InlineData("""Log.Information("Done{|AASL0011:.|}" + "");""")]
    [InlineData("""const string Empty = ""; Log.Information("Done{|AASL0011:.|}" + Empty);""")]
    public Task Trailing_period_considers_the_whole_template(string statement) => VerifyStatementAsync(statement);

    [Theory]
    [InlineData(""""Log.Information(@"""{|AASL0009:{userId}|}"" logged in", 1);"""")]
    [InlineData("""Log.Information("{|AASL0009:{userId}|}"!, 1);""")]
    [InlineData("Log.Information(\"\"\"  \n   {|AASL0009:{userId}|}\n   \"\"\", 1);")]
    public Task Holes_are_located_inside_unusual_literals(string statement) => VerifyStatementAsync(statement);

    [Fact]
    public Task Wrapper_can_forward_its_own_template() => AnalyzerTestHost.VerifyAsync(
        /*lang=csharp*/ """
                        using Serilog;
                        using Serilog.Core;
                        static class Wrappers
                        {
                            [MessageTemplateFormatMethod("template")]
                            static void Audit(string template, string other, params object[] args)
                            {
                                Log.Information(template, args);
                                Log.Information({|AASL0007:other|}, args);
                                Log.Information({|AASL0007:template + "x"|}, args);
                            }

                            [MessageTemplateFormatMethod("template")]
                            static void Prefixed(string template, params object[] args)
                            {
                                template = "[App] " + template;
                                Log.Information({|AASL0007:template|}, args);
                            }

                            static void Unattributed(string template) => Log.Information({|AASL0007:template|});
                        }
                        """);

    [Fact]
    public Task Converted_arrays_are_opaque() => AnalyzerTestHost.VerifyAsync(
        /*lang=csharp*/ """
                        using Serilog;
                        class User { }
                        class Values
                        {
                            public static explicit operator Values(User[] users) => new();
                            public static explicit operator object[](Values values) => [1];
                        }
                        class C { void M() => Log.Information("{A}", (object[])(Values)new[] { new User() }); }
                        """,
        requireSuccessfulCompilation: true);

    [Fact]
    public Task Contextual_logger_accepts_categories_the_type_does_not_own() => AnalyzerTestHost.VerifyAsync(
        /*lang=csharp*/ """
                        using Microsoft.Extensions.Logging;
                        using Serilog;
                        class Worker
                        {
                            public Worker(Serilog.ILogger log) { }
                            public Worker(ILogger<Worker> log) { }
                        }
                        abstract class Base<TSelf>(ILogger<TSelf> log) { Serilog.ILogger L = Log.ForContext<TSelf>(); }
                        class Root
                        {
                            public Root(ILogger<Root> log, ILogger<Worker> workerLog) => new Worker(workerLog);
                            Worker Create() => new Worker(Log.ForContext<Worker>());
                            Worker CreateShort() => new(Log.ForContext<Worker>());
                        }
                        """);

    [Fact]
    public Task Auto_generated_marker_counts_only_in_leading_comments() => AnalyzerTestHost.VerifyAsync(
        /*lang=csharp*/ """
                        using Serilog;
                        class C
                        {
                            const string Header = "// <auto-generated/>";
                            void M() => Log.Information("{|AASL0009:{userId}|}", 1);
                        }
                        """);

    [Fact]
    public Task Auto_generated_marker_is_found_after_a_long_license_header() => AnalyzerTestHost.VerifyAsync(
        "// " + new string('x', 500) + /*lang=csharp*/ """

                                                       // <auto-generated/>
                                                       class C { void M() => Serilog.Log.Information("{userId}", 1); }
                                                       """);
}
