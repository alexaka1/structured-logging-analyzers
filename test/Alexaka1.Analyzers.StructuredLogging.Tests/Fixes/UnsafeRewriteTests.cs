using Alexaka1.Analyzers.StructuredLogging.CodeFixes;
using Alexaka1.Analyzers.StructuredLogging.Tests.Infrastructure;

using Xunit;

namespace Alexaka1.Analyzers.StructuredLogging.Tests.Fixes;

/// <summary>Rewrites that must either produce the exact safe result or not be offered.</summary>
public sealed class UnsafeRewriteTests
{
    private const string SnakeCase = "dotnet_code_quality.AASL.property_naming = snake_case";

    private static string Wrap(string statement) =>
        $$"""
          #nullable enable
          using System;
          using Microsoft.Extensions.Logging;
          using Serilog;
          using Serilog.Context;
          using ZLogger;
          class Operation { public Exception? LastError { get; set; } public bool TryFlush() => true; }
          class C
          {
              const int Width = 5;
              static int Next() => 1;
              static int count;
              static Exception Fail() { count++; return new Exception(); }
              static Exception Make() => new Exception();
              static Exception? error;
              static readonly Exception[] errors = [new()];
              [Serilog.Core.MessageTemplateFormatMethod("message")]
              static void Report(string message, params object[] values) { }
              static void Report(Exception exception, string message) { }
              static bool TryRead(out Exception? e) { e = null; return true; }
              [Serilog.Core.MessageTemplateFormatMethod("template")]
              static void Audit(string template, params object[] values) { }
              static void Audit(string message, int eventId) { }
              void M(ILogger<C> mel, ILogger<C>? maybe, NLog.Logger nlog, Exception ex, string name, int id, string[] names)
              {
                  {{statement}}
              }
          }
          """;

    private static Task VerifyAsync(string id, Type provider, string statement, string? expected) =>
        expected is null
            ? AnalyzerTestHost.VerifyNoFixAsync(Wrap(statement), id, provider)
            : AnalyzerTestHost.VerifyFixAsync(Wrap(statement), Wrap(expected), id, provider);

    [Theory]
    [InlineData("""maybe?.LogInformation({|AASL0007:$"x {id}"|});""", """maybe?.LogInformation("x {Id}", id);""")]
    [InlineData("""mel.LogInformation({|AASL0007:$"{id,Width}"|});""", """mel.LogInformation("{Id,5}", id);""")]
    [InlineData("""nlog.Info({|AASL0007:$"x {id}"|});""", """nlog.Info("x {Id}", id);""")]
    [InlineData("""mel.BeginScope({|AASL0007:$"x {id}"|});""", """mel.BeginScope("x {Id}", id);""")]
    [InlineData("mel.LogError(\n    ex, // why\n    {|AASL0007:$\"x {id}\"|});",
        "mel.LogError(\n    ex, // why\n    \"x {Id}\", id);")]
    [InlineData("""mel.LogInformation({|AASL0007:$"{id.ToString()} {string.Join(",", names)}"|});""",
        """mel.LogInformation("{Id} {Value}", id.ToString(), string.Join(",", names));""")]
    [InlineData("""mel.LogInformation({|AASL0007:$"{{Name}} {id}"|}, name);""", null)]
    [InlineData("""mel.LogInformation({|AASL0007:$"{{{name}}} {id}"|}, name);""", null)]
    [InlineData("""mel.LogInformation({|AASL0007:$"{names}"|});""", null)]
    [InlineData("""maybe?.LogInformation({|AASL0007:$"{names}"|});""", null)]
    [InlineData("""mel.LogInformation({|AASL0007:$"{ /* keep */ id}"|});""", null)]
    [InlineData("""Audit({|AASL0007:$"x {id}"|});""", null)]
    [InlineData("""Console.WriteLine($"{mel.BeginScope({|AASL0007:"x" + id|})}");""", null)]
    [InlineData("""((NLog.ILogger)nlog).Error({|AASL0007:$"Failed {ex}"|});""", null)]
    [InlineData("""mel.LogInformation({|AASL0007:$"{null}"|});""", null)]
    [InlineData("""mel.ZLogInformation({|AASL0007:$"{id}"|});""", null)]
    public Task Convert_interpolation(string statement, string? expected) =>
        VerifyAsync("AASL0007", typeof(ConvertInterpolatedTemplateCodeFixProvider), statement, expected);

    [Theory]
    [InlineData("""mel.LogError("a {Ex}", {|AASL0005:ex.GetBaseException()|});""",
        """mel.LogError(ex.GetBaseException(), "a");""")]
    [InlineData("""mel.LogError("a {user-id} {Ex}", id, {|AASL0005:ex|});""",
        """mel.LogError(ex, "a {user-id}", id);""")]
    [InlineData("""Log.Error("{Not A Hole} {Ex}", {|AASL0005:ex|});""", """Log.Error(ex, "{Not A Hole}");""")]
    [InlineData("""Log.Error("Error={Ex} Id={Id}", {|AASL0005:ex|}, id);""",
        """Log.Error(ex, "Error= Id={Id}", id);""")]
    [InlineData("Log.Error(\"\"\"\n    {Ex}\n    Line 2\n    \"\"\", {|AASL0005:ex|});",
        "Log.Error(ex, \"\"\"\n    \n    Line 2\n    \"\"\");")]
    [InlineData("Log.Error($$\"\"\"{Ex}\"\"\", {|AASL0005:ex|});", "Log.Error(ex, \"\");")]
    [InlineData("Log.Error(\"\"\"Failed \"x\" {Ex}\"\"\", {|AASL0005:ex|});",
        "Log.Error(ex, \"\"\"Failed \"x\" \"\"\");")]
    [InlineData("""Log.Error("{A} {Ex}", id, {|AASL0005:Make()|});""", """Log.Error(Make(), "{A}", id);""")]
    [InlineData("""Log.Error("{A} {Ex}", Next(), {|AASL0005:Make()|});""", null)]
    [InlineData("""Log.Error("{A} {Ex}", count, {|AASL0005:Fail()|});""", null)]
    [InlineData("""var e = ex; Log.Error("{A} {Ex}", e.Message, {|AASL0005:e = ex.InnerException!|});""", null)]
    [InlineData("""var n = 1; Log.Error("{A} {Ex}", n, {|AASL0005:(n = 2) > 1 ? ex : ex.InnerException|});""", null)]
    [InlineData("""int n; Log.Error("{A} {Ex}", n = 1, {|AASL0005:(n = 2) > 1 ? ex : ex.InnerException|});""", null)]
    [InlineData(
        """var e = ex; Log.Error<Func<string>, Exception>("{A} {Ex}", () => e.Message, {|AASL0005:e = ex.InnerException!|});""",
        null)]
    [InlineData("""Log.Error("{A} {Ex}", count++, {|AASL0005:ex|});""", """Log.Error(ex, "{A}", count++);""")]
    [InlineData("""Log.Error("{A} {Ex}", count, {|AASL0005:ex.GetBaseException()|});""",
        """Log.Error(ex.GetBaseException(), "{A}", count);""")]
    [InlineData("""Log.Error("{١} {Id}", {|AASL0005:ex|}, id);""", """Log.Error(ex, "{Id}", id);""")]
    [InlineData("""var op = new Operation(); Log.Error("{A} {Ex}", op.TryFlush(), {|AASL0005:op.LastError|});""", null)]
    [InlineData("""Log.Error("{A} {Ex}", Next(), {|AASL0005:ex.InnerException|});""",
        """Log.Error(ex.InnerException, "{A}", Next());""")]
    [InlineData(
        """var q = new System.Collections.Generic.Queue<Exception>(); Log.Error("{A} {Ex}", q.Count, {|AASL0005:q.Dequeue()|});""",
        null)]
    [InlineData("""mel.LogError("{A} {Ex}", names, {|AASL0005:ex|});""", null)]
    [InlineData("""nlog.Error("{A} {Ex}", names, {|AASL0005:ex|});""", null)]
    [InlineData("""mel.LogError("{Id, 5} {Ex}", id, {|AASL0005:ex|});""",
        """mel.LogError(ex, "{Id, 5}", id);""")]
    [InlineData("""mel.LogError("{{Hi}} {Ex}", {|AASL0005:ex|});""", null)]
    [InlineData("""mel.LogError("{{Hi}}", {|AASL0005:ex|});""", null)]
    [InlineData("""mel.LogError("{{Hi}} {A} {Ex}", id, {|AASL0005:ex|});""",
        """mel.LogError(ex, "{{Hi}} {A}", id);""")]
    [InlineData("""mel.LogError("a {A}", id, {|AASL0005:ex|});""", """mel.LogError(ex, "a {A}", id);""")]
    [InlineData("""Log.Error("{0} {1}", id, {|AASL0005:ex|});""", """Log.Error(ex, "{0}", id);""")]
    [InlineData("""Log.Error("{A} {0}", id, name, {|AASL0005:ex|});""", """Log.Error(ex, "{A} {0}", id, name);""")]
    [InlineData("""Report("Failed {Ex}", {|AASL0005:ex|});""", """Report(ex, "Failed");""")]
    [InlineData("""Report("Failed {Ex} {A}", {|AASL0005:ex|}, id);""", null)]
    [InlineData("""Log.Error("{A} {Ex}", int.TryParse(name, out count), {|AASL0005:errors[count]|});""", null)]
    [InlineData("""Log.Error("{A} {Ex}", count++, {|AASL0005:errors[count]|});""", null)]
    [InlineData("""Log.Error("{A} {Ex}", --count, {|AASL0005:errors[count]|});""", null)]
    [InlineData("""Log.Error("{A} {Ex}", (Func<int>)(() => Next()), {|AASL0005:Make()|});""",
        """Log.Error(Make(), "{A}", (Func<int>)(() => Next()));""")]
    [InlineData("""mel.ZLogErrorWithPayload(ex, "failed {0}", {|AASL0005:Make()|});""", null)]
    [InlineData("""mel.ZLogError("{{x}} {0}", {|AASL0005:ex|});""", null)]
    [InlineData("""nlog.Error("{Ex} {0} {Name}", {|AASL0005:ex|}, id, name);""", null)]
    [InlineData("""Log.Error("{A} {Ex}", (error = ex).Message, {|AASL0005:error|});""", null)]
    [InlineData("""Log.Error("{A} {Ex}", TryRead(out error), {|AASL0005:error|});""", null)]
    [InlineData("""mel.LogError("{Elapsed (ms)} {Ex} {Name}", id, {|AASL0005:ex|}, name);""", null)]
    [InlineData("""mel.LogError($"{id} {{Ex}} {{Name}}", {|AASL0005:ex|}, name);""", null)]
    [InlineData("""mel.LogError($"Failed {id}", {|AASL0005:ex|});""", """mel.LogError(ex, $"Failed {id}");""")]
    [InlineData("""Log.Error("Failed {event.2fa}: {Ex}", {|AASL0005:ex|});""",
        """Log.Error(ex, "Failed {event.2fa}:");""")]
    [InlineData("""Log.Error("a {Ex}", propertyValue: /* why */ {|AASL0005:ex|});""",
        """Log.Error(/* why */ ex, "a");""")]
    [InlineData("""Log.Error("{Not A Hole} {1} {0}", id, {|AASL0005:ex|});""", null)]
    [InlineData("""Log.Error("{Not A Hole} {Ex} {1}", {|AASL0005:ex|}, id);""", null)]
    [InlineData("""Log.Error("{9Id} {Ex}", {|AASL0005:ex|});""", """Log.Error(ex, "{9Id}");""")]
    [InlineData("""Log.Error("\x1{Ex}a", {|AASL0005:ex|});""", null)]
    [InlineData("""Log.Error("a1{Ex}b", {|AASL0005:ex|});""", """Log.Error(ex, "a1b");""")]
    [InlineData("""Log.Error("x1{Ex}a", {|AASL0005:ex|});""", """Log.Error(ex, "x1a");""")]
    [InlineData("""Log.Error("\t1{Ex}a", {|AASL0005:ex|});""", """Log.Error(ex, "\t1a");""")]
    [InlineData("""Log.Error("\u00e9{Ex}a", {|AASL0005:ex|});""", """Log.Error(ex, "\u00e9a");""")]
    [InlineData(""""Log.Error(@"""{Ex}"" x", {|AASL0005:ex|});"""", """"""Log.Error(ex, @""""" x");"""""")]
    [InlineData("Log.Error(\"\"\"a\"\"{Ex}\"b\"\"\", {|AASL0005:ex|});", null)]
    [InlineData("Log.Error($$\"\"\"a\"\"{Ex}\"b\"\"\", {|AASL0005:ex|});", null)]
    [InlineData("Log.Error(\"\"\"\n    \"\"{Ex}\"\n    \"\"\", {|AASL0005:ex|});", null)]
    [InlineData("""mel.LogError("{A} {Ex}", new object[] { id, {|AASL0005:ex|} });""", null)]
    [InlineData("Log.Error(\"{A} {Ex}\",\n#if !DEBUG\n    id,\n#endif\n    {|AASL0005:ex|});", null)]
    public Task Move_exception(string statement, string? expected) =>
        VerifyAsync("AASL0005", typeof(MoveExceptionArgumentCodeFixProvider), statement, expected);

    [Theory]
    [InlineData("Log.Information(\"\"\"{|AASL0011:.|}\"\"\");", "Log.Information(\"\");")]
    [InlineData("Log.Information($\"\"\"{|AASL0011:.|}\"\"\");", "Log.Information(\"\");")]
    [InlineData("Log.Information(\"\"\"Rejected \"x\"{|AASL0011:.|}\"\"\");", null)]
    public Task Remove_period(string statement, string? expected) =>
        VerifyAsync("AASL0011", typeof(RemoveTrailingPeriodCodeFixProvider), statement, expected);

    [Theory]
    [InlineData("""Log.Information("{|AASL0009:{userId}|} {user_id}", 1, 2);""")]
    [InlineData("""Log.Information("{|AASL0009:{userId}|} {UserId}", 1, 2);""")]
    [InlineData("""Log.Information("{|AASL0009:{user" + /* keep */ @"_id}|}\n", 1);""")]
    public Task Rename_is_withheld_when_it_would_lose_data(string statement) =>
        VerifyAsync("AASL0009", typeof(RenameTemplatePropertyCodeFixProvider), statement, expected: null);

    [Fact]
    public Task Duplicate_text_holes_have_no_rename() => VerifyAsync(
        "AASL0006",
        typeof(RenameTemplatePropertyCodeFixProvider),
        """Log.Information("{|AASL0006:{9Id}|} {9Id} {Name}", id);""",
        expected: null);

    [Fact]
    public Task Duplicate_rename_avoids_names_of_later_holes() => AnalyzerTestHost.VerifyFixAsync(
        Wrap("""Log.Information("{X} {|AASL0006:{X}|} {X2}", 1, 2, 3);"""),
        Wrap("""Log.Information("{X} {X3} {X2}", 1, 2, 3);"""),
        "AASL0006",
        typeof(RenameTemplatePropertyCodeFixProvider),
        remainingCount: 0);

    [Fact]
    public Task Duplicate_rename_avoids_names_of_other_duplicates() => AnalyzerTestHost.VerifyFixAsync(
        Wrap("""Log.Information("{|AASL0006:{X}|} {X} {Id} {Id}", id, 1, 2, 3);"""),
        Wrap("""Log.Information("{Id2} {X} {Id} {Id}", id, 1, 2, 3);"""),
        "AASL0006",
        typeof(RenameTemplatePropertyCodeFixProvider),
        remainingCount: 2);

    // NLog formats by index while the first hole is positional, so a partial rename breaks the output.
    [Fact]
    public Task Nlog_positional_rename_covers_the_whole_template() => AnalyzerTestHost.VerifyFixAsync(
        Wrap("""nlog.Info("{|AASL0008:{0, 5}|} {1}", id, name);"""),
        Wrap("""nlog.Info("{Id, 5} {Name}", id, name);"""),
        "AASL0008",
        typeof(RenameTemplatePropertyCodeFixProvider),
        remainingCount: 0);

    [Fact]
    public Task Nlog_positional_rename_needs_every_name() => VerifyAsync(
        "AASL0008",
        typeof(RenameTemplatePropertyCodeFixProvider),
        """nlog.Info("{|AASL0008:{0}|} {1}", id, 5);""",
        expected: null);

    [Fact]
    public Task Context_property_rename_keeps_comments() => VerifyAsync(
        "AASL0010",
        typeof(RenameContextPropertyCodeFixProvider),
        """LogContext.PushProperty({|AASL0010:"user_id"|} /* dashboards */, id);""",
        """LogContext.PushProperty("UserId" /* dashboards */, id);""");

    [Theory]
    [InlineData("{|AASL0009:{user_id}|}", "int user_id", null)]
    [InlineData("{|AASL0009:{userId}|}", "int userId", SnakeCase)]
    public Task LoggerMessage_rename_must_match_a_parameter(string hole, string parameter, string? editorConfig) =>
        AnalyzerTestHost.VerifyNoFixAsync(
            LoggerMessage($"\"{hole}\"", parameter),
            "AASL0009",
            typeof(RenameTemplatePropertyCodeFixProvider),
            editorConfig);

    // The options argument is not a value for the hole.
    [Fact]
    public Task Define_options_do_not_name_a_property() => VerifyAsync(
        "AASL0008",
        typeof(RenameTemplatePropertyCodeFixProvider),
        """LoggerMessage.Define<int>(LogLevel.Information, 1, "{|AASL0008:{0}|}", new LogDefineOptions());""",
        expected: null);

    // A local with the same name does not count as a second use of the constant.
    [Theory]
    [InlineData("string M() { var Message = \"\"; return Message; }", true)]
    [InlineData("string M() => Message;", false)]
    public Task Constant_is_rewritten_only_when_nothing_else_uses_it(string otherMember, bool isExclusive)
    {
        string Source(string hole) =>
            $$"""
              using Microsoft.Extensions.Logging;
              partial class Messages
              {
                  private const string Message = "{{hole}}";
                  [LoggerMessage(1, LogLevel.Information, Message)]
                  static partial void Write(ILogger logger, int orderId);
                  {{otherMember}}
              }
              """;

        return isExclusive
            ? AnalyzerTestHost.VerifyFixAsync(Source("{|AASL0008:{0}|}"), Source("{OrderId}"), "AASL0008",
                typeof(RenameTemplatePropertyCodeFixProvider))
            : AnalyzerTestHost.VerifyNoFixAsync(Source("{|AASL0008:{0}|}"), "AASL0008",
                typeof(RenameTemplatePropertyCodeFixProvider));
    }

    [Fact]
    public Task LoggerMessage_positional_rename_must_match_a_parameter() =>
        AnalyzerTestHost.VerifyNoFixAsync(
            LoggerMessage("\"{|AASL0008:{0}|}\"", "int userId"),
            "AASL0008",
            typeof(RenameTemplatePropertyCodeFixProvider),
            SnakeCase);

    [Fact]
    public Task LoggerMessage_rename_can_repair_a_mismatched_hole() =>
        AnalyzerTestHost.VerifyFixAsync(
            LoggerMessage("\"{|AASL0009:{user_id}|}\"", "int userId"),
            LoggerMessage("\"{UserId}\"", "int userId"),
            "AASL0009",
            typeof(RenameTemplatePropertyCodeFixProvider));

    [Fact]
    public Task LoggerMessage_rename_edits_the_right_part_of_a_concatenated_constant() =>
        AnalyzerTestHost.VerifyFixAsync(
            LoggerMessage("Message", "int orderId", "\"Hello there \" + \"and {|AASL0009:{orderId}|} padding\""),
            LoggerMessage("Message", "int orderId", "\"Hello there \" + \"and {OrderId} padding\""),
            "AASL0009",
            typeof(RenameTemplatePropertyCodeFixProvider));

    private static string LoggerMessage(string message, string parameter, string constant = "\"\"") =>
        $$"""
          using Microsoft.Extensions.Logging;
          partial class Messages
          {
              private const string Message = {{constant}};
              [LoggerMessage(1, LogLevel.Information, {{message}})]
              static partial void Write(ILogger logger, {{parameter}});
          }
          """;

    [Fact]
    public Task Category_fix_leaves_constructors_with_their_own_logger_alone()
    {
        const string rest = " public C(ILogger<C> log, ILogger<Other> other) { } }";
        const string usings = "using Microsoft.Extensions.Logging; class Other { } class C {";
        return AnalyzerTestHost.VerifyFixAsync(
            usings + " public C({|AASL0004:ILogger<Other>|} log) { }" + rest,
            usings + " public C(ILogger<C> log) { }" + rest,
            "AASL0004",
            typeof(ReplaceContextualLoggerTypeCodeFixProvider));
    }

    [Theory]
    [InlineData("static class S { static Serilog.ILogger L = {|AASL0004:Log.ForContext<Other>()|}; }")]
    [InlineData("ref struct S({|AASL0004:ILogger<Other>|} log) { }")]
    [InlineData("class S({|AASL0004:ILogger<Other>|} log) { Other Create() => new(log); }")]
    [InlineData("""
                class S
                {
                    ILogger<Other> _log = new LoggerFactory().CreateLogger<Other>();
                    public S({|AASL0004:ILogger<Other>|} log) => _log = log;
                }
                """)]
    [InlineData("""
                class S
                {
                    ILogger<Other> _log;
                    public S({|AASL0004:ILogger<Other>|} log) { _log = log; NeedsOwn(log); }
                    public S(ILogger<S> own, ILogger<Other> other) => _log = other;
                    static void NeedsOwn(ILogger<S> log) { }
                }
                """)]
    public Task Category_fix_is_withheld_when_it_would_not_compile(string type) =>
        AnalyzerTestHost.VerifyNoFixAsync(
            $$"""
              using Microsoft.Extensions.Logging;
              using Serilog;
              class Other { public Other(ILogger<Other> log) { } }
              class LoggerFactory { public ILogger<T> CreateLogger<T>() => null!; }
              {{type}}
              """,
            "AASL0004",
            typeof(ReplaceContextualLoggerTypeCodeFixProvider));
}
