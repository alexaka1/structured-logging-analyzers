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
          using System.Linq;
          using Microsoft.Extensions.Logging;
          using Serilog;
          using Serilog.Context;
          using ZLogger;
          class Operation { public Exception? LastError { get; set; } public bool TryFlush() => true; }
          class CountedException : Exception { }
          class Base { protected static int inherited; }
          class C(Exception captured) : Base
          {
              const int Width = 5;
              static int Next() => 1;
              static int count;
              static Exception Fail() { count++; return new Exception(); }
              static Exception Make() => new Exception();
              static Exception? error;
              static readonly Exception[] errors = [new()];
              static readonly int Limit = 1;
              static readonly System.Collections.Generic.Queue<Exception> pending = new();
              static Exception Take() => pending.Dequeue();
              [Serilog.Core.MessageTemplateFormatMethod("template")]
              static string Event(string template, int eventId, params object[] values) => template;
              [Serilog.Core.MessageTemplateFormatMethod("template")]
              static string Event(Exception exception, string template, params object[] values) => template;
              [Serilog.Core.MessageTemplateFormatMethod("template")]
              static void Failure(string template, Exception cause, params object[] values) { }
              [Serilog.Core.MessageTemplateFormatMethod("template")]
              static void Failure(Exception cause, string template, params object[] values) { }
              [Serilog.Core.MessageTemplateFormatMethod("template")]
              static void Swapped(string template, object a, object b, object error) { }
              [Serilog.Core.MessageTemplateFormatMethod("template")]
              static string? Named(string template, params object[] values) => template;
              [Serilog.Core.MessageTemplateFormatMethod("template")]
              static string? Named(Exception error, string template, params object[] values) => template;
              [Serilog.Core.MessageTemplateFormatMethod("template")]
              static void Traced(string template, params object[] values) { }
              [Serilog.Core.MessageTemplateFormatMethod("template")]
              static void Traced(Exception error, string template,
                  [System.Runtime.CompilerServices.CallerMemberName] string caller = "") { }
              [Serilog.Core.MessageTemplateFormatMethod("template")]
              static void Moved(string template, string value, object error) { }
              [Serilog.Core.MessageTemplateFormatMethod("template")]
              static void Moved(Exception error, string other, string template) { }
              [Serilog.Core.MessageTemplateFormatMethod("template")]
              static void Context(object context, string template, params object[] values) { }
              [Serilog.Core.MessageTemplateFormatMethod("template")]
              static void Context(Exception error, object context, string template, params object[] values) { }
              [Serilog.Core.MessageTemplateFormatMethod("template")]
              static void Rest(string template, object first, params object[] rest) { }
              [Serilog.Core.MessageTemplateFormatMethod("template")]
              static void Rest(Exception error, string template, object first, params object[] rest) { }
              [Serilog.Core.MessageTemplateFormatMethod("template")]
              static void Dynamic(string template, dynamic first, params object[] rest) { }
              [Serilog.Core.MessageTemplateFormatMethod("template")]
              static void Dynamic(Exception error, string template, dynamic first, params object[] rest) { }
              [Serilog.Core.MessageTemplateFormatMethod("template")]
              static void Swapped(Exception error, string template, object b, object a) { }
              [Serilog.Core.MessageTemplateFormatMethod("template")]
              static void Forbidden(string template, params object[] values) { }
              [Obsolete("Use Write", true)]
              [Serilog.Core.MessageTemplateFormatMethod("template")]
              static void Forbidden(Exception error, string template, params object[] values) { }
              [Serilog.Core.MessageTemplateFormatMethod("template")]
              static string Returns(string template, params object[] values) => template;
              [Serilog.Core.MessageTemplateFormatMethod("template")]
              static int Returns(Exception exception, string template, params object[] values) => 0;
              [Serilog.Core.MessageTemplateFormatMethod("message")]
              static void Report(string message, params object[] values) { }
              static void Report(Exception exception, string message) { }
              static bool TryRead(out Exception? e) { e = null; return true; }
              [Serilog.Core.MessageTemplateFormatMethod("template")]
              static void Audit(string template, params object[] values) { }
              static void Audit(string message, int eventId) { }
              [Serilog.Core.MessageTemplateFormatMethod("template")]
              static void Tagged(string template, string tag = "none", params object[] values) { }
              [Serilog.Core.MessageTemplateFormatMethod("template")]
              static void Tagged(Exception exception, string template, string tag = "none", params object[] values) { }
              [Serilog.Core.MessageTemplateFormatMethod("template")]
              static void Mixed(string template, object first, string tag, params object[] values) { }
              [Serilog.Core.MessageTemplateFormatMethod("template")]
              static void Mixed(Exception exception, string template, object first, string tag, params object[] values) { }
              [Serilog.Core.MessageTemplateFormatMethod("template")]
              static void First(string template, object first, params object[] rest) { }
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
    [InlineData("mel.LogInformation(\n    {|AASL0007:$\"x {name.Length}\"|}\n#pragma warning restore CA2254\n);",
        "mel.LogInformation(\n    \"x {Length}\", name.Length\n#pragma warning restore CA2254\n);")]
    [InlineData("mel.LogInformation(\n    {|AASL0007:$\"x {id}\"|} // why\n);",
        "mel.LogInformation(\n    \"x {Id}\", id // why\n);")]
    [InlineData("""mel.LogInformation({|AASL0007:$"x {name}"|} id);""", null)]
    [InlineData("""Tagged({|AASL0007:$"x {name}"|});""", null)]
    [InlineData("""mel.LogInformation({|AASL0007:$"{id < count} {Width > (count + 1)}"|});""", null)]
    [InlineData("""First({|AASL0007:$"x {name}"|}, id);""", """First("x {Name}", name, id);""")]
    [InlineData("""mel.LogInformation({|AASL0007:$"{id, 5}"|});""", """mel.LogInformation("{Id,5}", id);""")]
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
    [InlineData("""var n = 1; Log.Error("{A} {Ex}", n, {|AASL0005:(n = 2) > 1 ? ex : ex.InnerException|});""", null)]
    [InlineData(
        """var e = ex; Log.Error("{A} {Ex}", (Func<Exception>)(() => e), {|AASL0005:e = ex.InnerException!|});""",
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
    [InlineData("""Log.Error("x1{Ex}a", {|AASL0005:ex|});""", """Log.Error(ex, "x1a");""")]
    [InlineData("""Log.Error("\t1{Ex}a", {|AASL0005:ex|});""", """Log.Error(ex, "\t1a");""")]
    [InlineData("""Log.Error("\u00e9{Ex}a", {|AASL0005:ex|});""", """Log.Error(ex, "\u00e9a");""")]
    [InlineData(""""Log.Error(@"""{Ex}"" x", {|AASL0005:ex|});"""", """"""Log.Error(ex, @""""" x");"""""")]
    [InlineData("Log.Error(\"\"\"a\"\"{Ex}\"b\"\"\", {|AASL0005:ex|});", null)]
    [InlineData("Log.Error($$\"\"\"a\"\"{Ex}\"b\"\"\", {|AASL0005:ex|});", null)]
    [InlineData("Log.Error(\"\"\"\n    \"\"{Ex}\"\n    \"\"\", {|AASL0005:ex|});", null)]
    [InlineData("""mel.LogError("{A} {Ex}", new object[] { id, {|AASL0005:ex|} });""", null)]
    [InlineData("Log.Error(\"{A} {Ex}\",\n#if !DEBUG\n    id,\n#endif\n    {|AASL0005:ex|});", null)]
    [InlineData(
        """Exception? last = null; int Retry() { last = ex; return 1; } Log.Error("{A} {Ex}", Retry(), {|AASL0005:last|});""",
        null)]
    [InlineData(
        """Exception? last = null; Func<int> retry = () => { last = ex; return 1; }; Log.Error("{A} {Ex}", retry(), {|AASL0005:last|});""",
        null)]
    [InlineData(
        """Func<int> fail = () => { error = ex; return 1; }; Log.Error("{A} {Ex}", fail(), {|AASL0005:error|});""",
        null)]
    [InlineData("""Log.Error("{A} {Ex}", pending.Count, {|AASL0005:Take()|});""", null)]
    [InlineData("""Log.Error("{A} {Ex}", inherited, {|AASL0005:Take()|});""", null)]
    [InlineData("""var op = new Operation(); Log.Error("{A} {Ex}", Next(), {|AASL0005:op.LastError|});""", null)]
    [InlineData("""var all = errors; Log.Error("{A} {Ex}", (all[0] = ex).Message, {|AASL0005:all[0]|});""", null)]
    [InlineData("""Log.Error("{A} {Ex}", names is ["a"], {|AASL0005:Take()|});""", null)]
    [InlineData("""Log.Error("{A} {Ex}", ex.Source, {|AASL0005:Take()|});""", null)]
    [InlineData("""var other = ex; Log.Error("{A} {Ex}", Next(), {|AASL0005:ex ?? throw other|});""", null)]
    [InlineData(
        """Exception? last = null; var q = from n in names select (last = ex).Message; Log.Error("{A} {Ex}", q.First(), {|AASL0005:last|});""",
        null)]
    [InlineData("""var all = errors; Log.Error("{A} {Ex}", Next(), {|AASL0005:all[0]|});""", null)]
    [InlineData("""Log.Error("{A} {Ex}", Next(), {|AASL0005:captured|});""", null)]
    [InlineData("""Log.Error("{A} {Ex}", Environment.CurrentDirectory, {|AASL0005:Take()|});""", null)]
    [InlineData("""Log.Error("{A} {Ex} {B}", id < count, {|AASL0005:ex!|}, Width > (count + 1));""", null)]
    [InlineData("""Log.Error("{A} {Ex}", count, {|AASL0005:new CountedException()|});""", null)]
    [InlineData("""Log.Error("{A} {Ex}", count, {|AASL0005:new InvalidOperationException(name)|});""",
        """Log.Error(new InvalidOperationException(name), "{A}", count);""")]
    [InlineData("""Log.Error("{A} {Ex}", Limit, {|AASL0005:Take()|});""", """Log.Error(Take(), "{A}", Limit);""")]
    [InlineData("""int Size() => ex.Message.Length; Log.Error("{A} {Ex}", Size(), {|AASL0005:ex|});""",
        """int Size() => ex.Message.Length; Log.Error(ex, "{A}", Size());""")]
    [InlineData(
        """Func<int> size = () => 1; Action<Exception> report = e => Log.Error("{A} {Ex}", size(), {|AASL0005:e|});""",
        """Func<int> size = () => 1; Action<Exception> report = e => Log.Error(e, "{A}", size());""")]
    [InlineData(
        """void Run() { int Size() => 1; try { } catch (Exception e) { Log.Error("{A} {Ex}", Size(), {|AASL0005:e.InnerException|}); } }""",
        """void Run() { int Size() => 1; try { } catch (Exception e) { Log.Error(e.InnerException, "{A}", Size()); } }""")]
    [InlineData(
        """Action run = () => { var e = ex; int Retry() { e = new Exception(); return 1; } Log.Error("{A} {Ex}", Retry(), {|AASL0005:e|}); };""",
        null)]
    [InlineData("""Func<int> size = () => 1; Log.Error("{A} {Ex}", size(), {|AASL0005:ex.InnerException|});""",
        """Func<int> size = () => 1; Log.Error(ex.InnerException, "{A}", size());""")]
    [InlineData("""mel.LogError("{A} {Ex} {Name}", id, {|AASL0005:ex|} name);""", null)]
    [InlineData("""mel.LogError("Failed {Ex}", {|AASL0005:new Exception(name|};""", null)]
    [InlineData("""Log.Error("Failed {Ex}", {|AASL0005:ex|}, id);""", null)]
    [InlineData("""mel.LogError("Failed {Ex}", {|AASL0005:ex|}, id);""", """mel.LogError(ex, "Failed", id);""")]
    [InlineData("""Log.Error("{0} failed {Ex}", id, {|AASL0005:ex|}, name);""", null)]
    [InlineData("""Log.Error("{A} failed {Ex}", id, {|AASL0005:ex|}, name);""",
        """Log.Error(ex, "{A} failed", id, name);""")]
    [InlineData(
        """Exception? last = null; var retry = System.Threading.Tasks.Task.Run(() => last = ex); Log.Error("{A} {Ex}", retry.Wait(1), {|AASL0005:last|});""",
        null)]
    [InlineData("""Swapped("{A} {B} {Ex}", a: 1, b: 2, error: {|AASL0005:ex|});""", null)]
    [InlineData("""name = Named("Failed {Ex}", {|AASL0005:ex|})!;""", """name = Named(ex, "Failed")!;""")]
    [InlineData("""Traced("Failed {A} {Ex}", name, {|AASL0005:ex|});""", null)]
    [InlineData("""Moved("Failed {A} {Ex}", name, {|AASL0005:ex|});""", null)]
    [InlineData("""Context(ex, "Failed {Ex}", {|AASL0005:Make()|});""", null)]
    [InlineData("""Rest("{Ex} {A} {B}", {|AASL0005:ex|}, new object[] { 1, 2 });""", null)]
    [InlineData("""Dynamic("{A} {B} {Ex}", id, name, {|AASL0005:ex|});""", """Dynamic(ex, "{A} {B}", id, name);""")]
    [InlineData("""Forbidden("Failed {Ex}", {|AASL0005:ex|});""", null)]
    [InlineData("""Event("Failed {Name} {Ex}", id, name, {|AASL0005:ex|});""", null)]
    [InlineData("""Failure("Failed {Id} {Ex}", ex, id, {|AASL0005:Make()|});""", null)]
    [InlineData("""Mixed("Failed {Ex} {Name}", {|AASL0005:ex|}, "db", name);""", null)]
    [InlineData("""Returns("Failed {Ex}", {|AASL0005:ex|});""", """Returns(ex, "Failed");""")]
    [InlineData("""var text = Returns("Failed {Ex}", {|AASL0005:ex|});""", null)]
    [InlineData("""Tagged("Failed {Ex}", "db", {|AASL0005:ex|});""", """Tagged(ex, "Failed", "db");""")]
    [InlineData("""Tagged("{Ex} {Id}", "db", {|AASL0005:ex|}, id);""", """Tagged(ex, "{Id}", "db", id);""")]
    [InlineData("mel.LogError(\"Failed {Op} {Ex}\", id,\n    // why\n    {|AASL0005:ex|});",
        "mel.LogError(// why\n    ex, \"Failed {Op}\", id);")]
    [InlineData("""const string Message = "Failed {Ex}"; Log.Error(Message, {|AASL0005:ex|});""", null)]
    [InlineData("""Log.Error("{A} {Ex}", Next() + 1, {|AASL0005:Make()|});""", null)]
    [InlineData(
        """Exception? last = null; int Retry() { last = ex; return 1; } Log.Error("{A} {Ex}", Retry().ToString(), {|AASL0005:last|});""",
        null)]
    [InlineData("Log.Error(\"\"\"{Ex} failed\"\"\", {|AASL0005:ex|});", "Log.Error(ex, \"\"\"failed\"\"\");")]
    [InlineData("Log.Error(\"\"\"Failed \"{Ex}\" now\"\"\", {|AASL0005:ex|});",
        "Log.Error(ex, \"\"\"Failed \"\" now\"\"\");")]
    [InlineData("Log.Error(\"\"\"{Ex}\"x\" failed\"\"\", {|AASL0005:ex|});", null)]
    [InlineData("""mel.LogError("Failed {Elapsed (ms)}", {|AASL0005:ex|});""", null)]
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

    // Fix All drops a fix whose text change overlaps another one, so each change must stay inside its call.
    [Fact]
    public Task Convert_interpolation_document_converts_every_call()
    {
        static string Search(string first, string second) =>
            $$"""
              using System.Collections.Generic;
              class Cache { public string Id = ""; public Dictionary<string, List<int>> Queries = new(); }
              class C
              {
                  static string Serialize(string query) => query;
                  List<int>? Search(NLog.Logger log, Dictionary<string, Cache> caches, string id, string query)
                  {
                      var cache = caches[id];
                      var hit = cache.Queries.ContainsKey(query);
                      log.Debug({{first}});
                      if (!hit)
                          return null;
                      var releases = cache.Queries[query];
                      log.Debug({{second}});
                      return releases;
                  }
              }
              """;

        return AnalyzerTestHost.VerifyFixAllAsync(
            Search("""{|AASL0007:$"Search {cache.Id} / Hit: {hit} / Query: {Serialize(query)}"|}""",
                """{|AASL0007:$"Hit {cache.Id} / Found: {releases.Count}"|}"""),
            Search("\"Search {Id} / Hit: {Hit} / Query: {Serialize}\", cache.Id, hit, Serialize(query)",
                "\"Hit {Id} / Found: {Count}\", cache.Id, releases.Count"),
            "AASL0007",
            typeof(ConvertInterpolatedTemplateCodeFixProvider));
    }

    [Theory]
    [InlineData("{|AASL0003:LogContext.PushProperty(\n    \"Order\",\n    new Random()\n)|};",
        "LogContext.PushProperty(\n    \"Order\",\n    new Random(), destructureObjects: true\n);")]
    [InlineData("""{|AASL0003:LogContext.PushProperty("Order", new Random(|};""", null)]
    [InlineData("""Console.WriteLine({|AASL0003:LogContext.PushProperty("Order", new Random())|});""",
        """Console.WriteLine(LogContext.PushProperty("Order", new Random(), destructureObjects: true));""")]
    public Task Destructure_context_property(string statement, string? expected) =>
        VerifyAsync("AASL0003", typeof(AddContextDestructuringCodeFixProvider), statement, expected);

    [Theory]
    [InlineData("LogContext.PushProperty(\"user_id, id);")]
    [InlineData("LogContext.PushProperty(@\"user_id, id);")]
    public Task Unterminated_context_property_name_is_ignored(string statement) =>
        AnalyzerTestHost.VerifyAsync(Wrap(statement));

    [Theory]
    [InlineData("""var f = (int a = 1) => a; Log.Information("{F}", f);""")]
    public Task Lambdas_are_not_anonymous_objects(string statement) =>
        AnalyzerTestHost.VerifyAsync(Wrap(statement), requireSuccessfulCompilation: true);

    [Theory]
    [InlineData("""Tagged("x {|AASL0008:{0}|}", name, id);""", """Tagged("x {Id}", name, id);""")]
    [InlineData("""First("x {|AASL0008:{0}|}", name, id);""", """First("x {Name}", name, id);""")]
    public Task Positional_rename_uses_only_template_values(string statement, string expected) =>
        VerifyAsync("AASL0008", typeof(RenameTemplatePropertyCodeFixProvider), statement, expected);

    [Fact]
    public Task Move_exception_is_withheld_when_a_top_level_function_changes_it() =>
        AnalyzerTestHost.VerifyNoFixAsync(
            """
            using System;
            using Serilog;
            Exception last = null;
            Log.Error("{A} {Ex}", Retry(), {|AASL0005:last|});
            int Retry() { last = new Exception(); return 1; }
            """,
            "AASL0005",
            typeof(MoveExceptionArgumentCodeFixProvider));

    // `last` and `n` are read by the exception or by the argument that it moves past.
    [Theory]
    [InlineData("Action change = () => Set(out last);")]
    [InlineData("Action change = () => Swap(ref last);")]
    [InlineData("Action change = () => (last, _) = (ex, 1);")]
    [InlineData("Action change = () => last ??= ex;")]
    [InlineData("Action change = () => @last = ex;")]
    [InlineData("Action change = () => l\\u0061st = ex;")]
    [InlineData("Action change = () => { ref var alias = ref last; last = ex; };")]
    [InlineData("Action change = () => { foreach (var e in errors) { Action inner = () => last = e; } };")]
    [InlineData("Action change = delegate { last = ex; };")]
    [InlineData("void Change() => last = ex;")]
    [InlineData("void Change() { void Inner() { last = ex; } }")]
    [InlineData("var change = from name in names where (last = ex) != null select name;")]
    [InlineData("Action change = () => { last = ; };")]
    public Task Move_exception_is_withheld_when_a_nested_function_assigns_it(string function) =>
        VerifyNestedFunctionAsync(function, "Next()", "last", isMoved: false);

    [Theory]
    [InlineData("Action change = () => n++;")]
    [InlineData("Action change = () => --n;")]
    [InlineData("Action change = () => n += 2;")]
    [InlineData("Action change = () => int.TryParse(\"1\", out n);")]
    [InlineData("Action change = () => { unsafe { int* p = &n; *p = 2; } };")]
    public Task Move_exception_is_withheld_when_a_nested_function_assigns_the_other_argument(string function) =>
        VerifyNestedFunctionAsync(function, "n", "Make()", isMoved: false);

    [Theory]
    [InlineData("Action read = () => Console.WriteLine(last);")]
    [InlineData("Action read = () => Console.WriteLine(nameof(last));")]
    [InlineData("Action read = () => Console.WriteLine(new { last = 1 });")]
    [InlineData("Action<Exception> own = last => last = ex;")]
    [InlineData("static void Own(Exception last) { last = new Exception(); }")]
    [InlineData("Action own = () => { foreach (var last in errors) Console.WriteLine(last); };")]
    [InlineData("Action own = () => { if (ex is var last) last = ex; };")]
    [InlineData("Action own = () => { Exception last = ex; last = new Exception(); };")]
    [InlineData("var own = from last in names select last.Length;")]
    [InlineData("Action other = () => { var n2 = 1; n2++; };")]
    public Task Move_exception_ignores_nested_functions_that_do_not_assign_it(string function) =>
        VerifyNestedFunctionAsync(function, "Next()", "last", isMoved: true);

    [Fact]
    public Task Move_exception_is_withheld_when_an_unrelated_nested_function_is_unfinished() =>
        VerifyNestedFunctionAsync("x => ;", "Next()", "last", isMoved: false);

    private static Task VerifyNestedFunctionAsync(string function, string argument, string exception, bool isMoved)
    {
        string Source(string call) =>
            $$"""
              using System;
              using System.Linq;
              using Serilog;
              Exception ex = new Exception(), last = ex;
              var n = 1;
              var names = args;
              var errors = new[] { ex };
              {{function}}
              {{call}}
              static int Next() => 1;
              static Exception Make() => new Exception();
              static void Set(out Exception e) => e = new Exception();
              static void Swap(ref Exception e) => e = new Exception();
              """;

        var marked = Source($$"""Log.Error("{A} {Ex}", {{argument}}, {|AASL0005:{{exception}}|});""");
        return isMoved
            ? AnalyzerTestHost.VerifyFixAsync(
                marked,
                Source($$"""Log.Error({{exception}}, "{A}", {{argument}});"""),
                "AASL0005",
                typeof(MoveExceptionArgumentCodeFixProvider))
            : AnalyzerTestHost.VerifyNoFixAsync(marked, "AASL0005", typeof(MoveExceptionArgumentCodeFixProvider));
    }

    // Without nullable reference types, the call has the type `string` although the method returns `string?`.
    [Fact]
    public Task Used_result_can_come_from_a_nullable_annotated_method()
    {
        const string source = """
                              #nullable enable
                              static class Wrapper
                              {
                                  [Serilog.Core.MessageTemplateFormatMethod("template")]
                                  public static string? Format(string template, params object[] values) => template;
                              }
                              #nullable disable
                              class C { string M(int id) => Wrapper.Format(0); }
                              """;
        return AnalyzerTestHost.VerifyFixAsync(
            source.Replace("0", "{|AASL0007:$\"x {id}\"|}", StringComparison.Ordinal),
            source.Replace("0", "\"x {Id}\", id", StringComparison.Ordinal),
            "AASL0007",
            typeof(ConvertInterpolatedTemplateCodeFixProvider));
    }

    [Fact]
    public Task Exception_stays_behind_the_assignment_of_a_readonly_field() => AnalyzerTestHost.VerifyNoFixAsync(
        /*lang=csharp*/ """
                        using System;
                        using Serilog;
                        class C
                        {
                            readonly Exception _error;
                            C(Exception ex) => Log.Error("{A} {Ex}", (_error = ex).Message, {|AASL0005:_error|});
                        }
                        """,
        "AASL0005",
        typeof(MoveExceptionArgumentCodeFixProvider));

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

    [Fact]
    public Task Unfinished_member_access_does_not_name_a_property() => VerifyAsync(
        "AASL0008",
        typeof(RenameTemplatePropertyCodeFixProvider),
        """mel.LogInformation("{|AASL0008:{0}|}", id.);""",
        expected: null);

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
    [InlineData("string M() => Messages<int>.Message;", false)]
    [InlineData("string M() { var Message = \"\"; return Message + Messages<T>.Message; }", false)]
    public Task Constant_is_rewritten_only_when_nothing_else_uses_it(string otherMember, bool isExclusive)
    {
        string Source(string hole) =>
            $$"""
              using Microsoft.Extensions.Logging;
              partial class Messages<T>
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
    public Task Constant_used_in_another_file_is_not_rewritten() => AnalyzerTestHost.VerifyNoFixAsync(
        LoggerMessage("Message", "int orderId", "\"{|AASL0009:{orderId}|}\""),
        "AASL0009",
        typeof(RenameTemplatePropertyCodeFixProvider),
        additionalSources: [("/0/Other.cs", "partial class Messages { string M() => Message; }")]);

    [Fact]
    public Task LoggerMessage_positional_rename_must_match_a_parameter() =>
        AnalyzerTestHost.VerifyNoFixAsync(
            LoggerMessage("\"{|AASL0008:{0}|}\"", "int userId"),
            "AASL0008",
            typeof(RenameTemplatePropertyCodeFixProvider),
            SnakeCase);

    [Theory]
    [InlineData("AASL0008", "{0} {|AASL0008:{1}|}", "int userId, string userID")]
    [InlineData("AASL0008", "{|AASL0008:{0}|} {1}", "int userId, string userID")]
    [InlineData("AASL0009", "{|AASL0009:{user_id}|}", "int userId, string user_id")]
    [InlineData("AASL0008", "{|AASL0008:{0}|}", "string Logger")]
    [InlineData("AASL0009", "{|AASL0009:{_logger}|}", "string Logger")]
    public Task LoggerMessage_rename_must_keep_its_parameter(string id, string message, string parameters) =>
        AnalyzerTestHost.VerifyNoFixAsync(
            LoggerMessage($"\"{message}\"", parameters), id, typeof(RenameTemplatePropertyCodeFixProvider));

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
