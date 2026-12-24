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
              class Tree : Dictionary<string, Tree> { }
              class Graph : Dictionary<Graph, int> { }
              class Groups : IEnumerable<Groups[]>
              {
                  public IEnumerator<Groups[]> GetEnumerator() => throw null!;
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
    [InlineData("""nlog.Info({|AASL0007:$"User {id}"|});""")]
    [InlineData("""inlog.Info({|AASL0007:"User " + id|});""")]
    [InlineData("""nlog.Error(ex, {|AASL0007:$"User {id}"|});""")]
    [InlineData("""nlog.Log(NLog.LogLevel.Info, {|AASL0007:$"User {id}"|});""")]
    [InlineData("""nlog.Info("Done{|AASL0011:.|}");""")]
    [InlineData("""NLog.ILoggerExtensions.ForInfoEvent(nlog).Message({|AASL0007:$"User {id}"|}).Log();""")]
    public Task NLog_overloads_without_values_are_recognized(string statement) => VerifyStatementAsync(statement);

    // NLog prints these holes verbatim, so naming advice would change the message.
    [Fact]
    public Task NLog_holes_without_values_are_text() => VerifyStatementAsync("""nlog.Info("Use {user_id} or {0}");""");

    [Theory]
    [InlineData("""logger.ConditionalDebug(ex, "Order {|AASL0009:{orderId}|} failed", id);""")]
    [InlineData("""logger.ConditionalDebug(ex, "Order {|AASL0009:{orderId}|} failed", 1);""")]
    [InlineData("""logger.ConditionalDebug(ex, "Order {|AASL0009:{orderId}|} failed", args: id);""")]
    [InlineData("""logger.ConditionalTrace("Order {|AASL0009:{orderId}|} failed", values);""")]
    public Task NLog_extension_calls_with_a_value_are_checked(string statement) => AnalyzerTestHost.VerifyAsync(
        $$"""
          using System;
          using NLog;
          class C { void M(ILogger logger, Exception ex, int id, object[] values) { {{statement}} } }
          """,
        requireSuccessfulCompilation: true);

    [Theory]
    [InlineData("""mel.BeginScope({|AASL0007:$"Order {id}"|});""")]
    [InlineData("""mel.BeginScope({|AASL0007:"Order " + id|});""")]
    [InlineData("""mel.BeginScope("Order");""")]
    [InlineData("""mel.BeginScope(text);""")]
    [InlineData("""mel.BeginScope(text ?? "none");""")]
    public Task BeginScope_reports_text_assembled_in_place(string statement) => VerifyStatementAsync(statement);

    [Theory]
    [InlineData("mel.LogError(ex, null);")]
    [InlineData("mel.LogError(ex, default(string));")]
    [InlineData("mel.LogError(ex, string.Empty);")]
    [InlineData("mel.LogError(ex, {|AASL0007:text|});")]
    public Task Missing_message_is_constant(string statement) => VerifyStatementAsync(statement);

    [Theory]
    [InlineData("""mel.LogError("{A} {B}", new object[] { id, {|AASL0005:ex|} });""")]
    [InlineData("""mel.LogError("{A}", args: [{|AASL0005:ex|}]);""")]
    [InlineData("""Log.Error("{A}", (new object[] { {|AASL0005:ex|} }));""")]
    public Task Exception_in_explicit_params_array_is_reported(string statement) => VerifyStatementAsync(statement);

    [Theory]
    [InlineData("""mel.BeginScope("Handling {Error}", ex);""")]
    [InlineData("""NLog.ILoggerExtensions.ForErrorEvent(nlog).Message("{Error}", ex).Log();""")]
    public Task Exception_is_not_reported_without_an_exception_overload(string statement) =>
        VerifyStatementAsync(statement);

    [Theory]
    [InlineData("""Log.Information("{Errors}", new[] { ex });""")]
    [InlineData("""mel.LogError("{Id} {Errors}", id, new[] { ex });""")]
    public Task Array_of_exceptions_is_an_ordinary_value(string statement) => VerifyStatementAsync(statement);

    [Theory]
    [InlineData("""Log.Information("{|AASL0001:{A}|}", (new { Id = 1 }));""")]
    [InlineData("""Log.Information("{|AASL0001:{A}|}", new { Id = 1 }!);""")]
    [InlineData("""var value = new { Id = 1 }; Log.Information("{|AASL0001:{A}|}", value);""")]
    public Task Wrapped_values_are_classified_like_bare_ones(string statement) => VerifyStatementAsync(statement);

    [Theory]
    [InlineData("""Log.Information("{|AASL0002:{A}|}", new Dictionary<string, User>());""")]
    [InlineData("""Log.Information("{|AASL0002:{A}|}", (IDictionary<string, User>)null!);""")]
    [InlineData("""Log.Information("{|AASL0002:{A}|}", new List<List<User>>());""")]
    [InlineData("""Log.Information("{A}", new Dictionary<string, List<int>>());""")]
    [InlineData("""Log.Information("{A}", new List<List<int>>());""")]
    [InlineData("""Log.Information("{A}", new List<int>[0]);""")]
    [InlineData("""KeyValuePair<string, User>? pair = null; Log.Information("{|AASL0002:{A}|}", pair);""")]
    [InlineData("""Log.Information("{|AASL0002:{A}|}", (new object[] { user }));""")]
    [InlineData("""Log.Information("{|AASL0002:{A}|} {B}", new object[] { user });""")]
    [InlineData("""Log.Information("{A} {|AASL0002:{B}|}", new[] { (object)id, user });""")]
    [InlineData("""Log.Information("{A} {B}", [user, .. new object[] { id }]);""")]
    [InlineData("""Log.Information("{A}", new Node());""")]
    [InlineData("""Log.Information("{A}", new Tree());""")]
    [InlineData("""Log.Information("{A}", new Graph());""")]
    [InlineData("""Log.Information("{A}", new Groups());""")]
    [InlineData("""Log.Information("{|AASL0002:{A}|}", (IEnumerable<User>)null!);""")]
    [InlineData("""Log.Information("{A}", (IEnumerable<int>)null!);""")]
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
    [InlineData("""Log.Information("{|AASL0002:{A}|} {B}", user);""")]
    [InlineData("""Log.Information("{|AASL0009:{Not A Hole}|}", user);""")]
    public Task Holes_can_outnumber_the_values(string statement) => VerifyStatementAsync(statement);

    [Theory]
    [InlineData("""Write("{|AASL0001:{A}|} {B}", new { Id = 1 });""")]
    [InlineData("""Write("{|AASL0002:{A}|}", user, invalid: 1);""")]
    [InlineData("""Serilog.Log.Information("{|AASL0009:{a}|}", user, invalid: 1);""")]
    [InlineData("""mel.LogError(missing, "{|AASL0009:{user_id}|}", 1);""")]
    public Task Values_are_matched_in_wrappers_and_unfinished_calls(string statement) => AnalyzerTestHost.VerifyAsync(
        $$"""
          using Microsoft.Extensions.Logging;
          class User { }
          class C
          {
              [Serilog.Core.MessageTemplateFormatMethod("template")]
              static void Write(string template, params object[] args) { }
              void M(ILogger<C> mel, User user) { {{statement}} }
          }
          """);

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
    [InlineData("""Log.Information($"\t\r\n\0\a\b\f\v\'\"\\\x41\u0041\U0001F600 {|AASL0009:{{userId}}|}", 1);""")]
    [InlineData("""Log.Information("\t\r\n\0\a\b\f\v\'\"\\\x41\u0041\U0001F600 {|AASL0009:{userId}|}", 1);""")]
    [InlineData("""Log.Information($@"\t ""quoted"" {|AASL0009:{{userId}}|}", 1);""")]
    [InlineData("""Log.Information("a " + $"\t{|AASL0009:{{userId}}|}" + @"\t{|AASL0009:{userName}|}", 1, 2);""")]
    [InlineData("Log.Information(\"\"\"  \n   {|AASL0009:{userId}|}\n   \"\"\", 1);")]
    [InlineData("Log.Information(\"\"\"\n   {|AASL0009:{userId}|}\n\n   \"\"\", 1);")]
    public Task Holes_are_located_inside_unusual_literals(string statement) => VerifyStatementAsync(statement);

    [Theory]
    [InlineData("""{|AASL0003:Log.ForContext("User", user)|};""")]
    [InlineData("""Log.ForContext({|AASL0010:"user_id"|}, id);""")]
    [InlineData("""{|AASL0003:Log.Logger.ForContext("User", user)|};""")]
    [InlineData("""Log.ForContext("User", user, destructureObjects: true);""")]
    [InlineData("""Log.ForContext("UserId", id);""")]
    public Task Serilog_ForContext_property_is_checked(string statement) => VerifyStatementAsync(statement);

    // The names match NLog's API, but the types are not NLog's.
    [Fact]
    public Task Lookalike_loggers_are_ignored() => AnalyzerTestHost.VerifyAsync(
        /*lang=csharp*/ """
                        using System;
                        class Logger
                        {
                            public void Info(string message) { }
                            [Obsolete("message")] public void Warn(string message, params object[] args) { }
                            void M(int id) { Info($"User {id}."); Warn("{userId}.", id); }
                        }
                        class LogContext { public static void PushProperty(string name, object value) { } void M() => PushProperty("user_id", 1); }
                        class Uses
                        {
                            void M(Uses value)
                            {
                                Serilog.Log.Information("Ready");
                                NLog.ScopeContext.PushProperty("user_id", value);
                                MyApp.Context.LogContext.PushProperty("user_id", value);
                            }
                        }
                        namespace MyApp.Context { static class LogContext { public static void PushProperty(string name, object value) { } } }
                        """);

    [Fact]
    public Task Using_alias_inside_a_namespace_is_resolved() => AnalyzerTestHost.VerifyAsync(
        /*lang=csharp*/ """
                        using Microsoft.Extensions.Logging;
                        namespace Outer
                        {
                            class Other { }
                            namespace Inner
                            {
                                using OtherLogger = ILogger<Other>;
                                using Message = LoggerMessageAttribute;
                                partial class C({|AASL0004:OtherLogger|} log)
                                {
                                    [Message(1, LogLevel.Information, "Done{|AASL0011:.|}")]
                                    static partial void Done(ILogger log);
                                }
                            }
                        }
                        """);

    [Theory]
    [InlineData("// Copyright", false)]
    [InlineData("/* Copyright */", false)]
    [InlineData("/* <auto-generated> */", true)]
    public Task Only_generated_file_headers_skip_analysis(string header, bool skipped) =>
        AnalyzerTestHost.VerifyAsync(
            header + "\nclass C { void M() => Serilog.Log.Information(\"" +
            (skipped ? "{userId}" : "{|AASL0009:{userId}|}") + "\", 1); }");

    [Fact]
    public Task Other_ForContext_signatures_are_ignored() => AnalyzerTestHost.VerifyAsync(
        /*lang=csharp*/ """
                        class User { }
                        class Adapter : Serilog.ILogger
                        {
                            public void Write(Serilog.Events.LogEvent logEvent) { }
                            public Serilog.ILogger ForContext(string propertyName, object value, bool destructure = false) => this;
                            void M(User user) => ForContext("User", user);
                        }
                        class OtherAdapter : Serilog.ILogger
                        {
                            public void Write(Serilog.Events.LogEvent logEvent) { }
                            public Serilog.ILogger ForContext(string propertyName, object value, int destructureObjects = 0) => this;
                            void M(User user) => ForContext("User", user);
                        }
                        """,
        requireSuccessfulCompilation: true);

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
    public Task Attribute_on_an_overridden_method_applies() => AnalyzerTestHost.VerifyAsync(
        /*lang=csharp*/ """
                        using Serilog.Core;
                        class BaseLog
                        {
                            [MessageTemplateFormatMethod("template")]
                            public virtual void Write(string template, params object[] args) { }
                        }
                        class SubLog : BaseLog
                        {
                            public override void Write(string message, params object[] args) { }
                        }
                        class C { void M(SubLog log) => log.Write("{|AASL0009:{userId}|}", 1); }
                        """);

    [Theory]
    [InlineData("public void Write(Exception error, string template, params object[] args) { }", true)]
    [InlineData("private void Write(Exception error, string template, params object[] args) { }", false)]
    [InlineData("public static void Write(Exception error, string template, params object[] args) { }", false)]
    [InlineData("public void Write(ArgumentException error, string template, params object[] args) { }", false)]
    [InlineData(
        "public void Write<T>(T error, string template, params object[] args) where T : ArgumentException { }", false)]
    public Task Exception_overload_must_be_callable(string inherited, bool reported) => AnalyzerTestHost.VerifyAsync(
        $$"""
          using System;
          using Serilog.Core;
          class BaseLog
          {
              [MessageTemplateFormatMethod("template")]
              public virtual void Write(string template, params object[] args) { }
              [MessageTemplateFormatMethod("template")]
              {{inherited}}
          }
          class SubLog : BaseLog
          {
              public override void Write(string template, params object[] args) { }
          }
          class C { void M(SubLog log, Exception ex) => log.Write("{E}", {{(reported ? "{|AASL0005:ex|}" : "ex")}}); }
          """,
        requireSuccessfulCompilation: true);

    [Fact]
    public Task Explicit_type_arguments_do_not_hide_the_exception_overload() =>
        VerifyStatementAsync("""nlog.Error<Exception>("{A}", {|AASL0005:ex|});""");

    [Fact]
    public Task Protected_exception_overload_is_found_from_a_derived_type() => AnalyzerTestHost.VerifyAsync(
        /*lang=csharp*/ """
                        using System;
                        using Serilog.Core;
                        abstract class ServiceBase
                        {
                            [MessageTemplateFormatMethod("template")]
                            protected void LogError(string template, params object[] args) { }
                            [MessageTemplateFormatMethod("template")]
                            protected void LogError(Exception ex, string template, params object[] args) { }
                        }
                        class Service : ServiceBase
                        {
                            void M(Exception ex, int id) => LogError("Failed {Id} {Ex}", id, {|AASL0005:ex|});
                        }
                        """,
        requireSuccessfulCompilation: true);

    [Theory]
    [InlineData("IEquatable<T>", "{|AASL0005:ex|}")]
    [InlineData("IDisposable", "ex")]
    public Task Generic_exception_overload_must_accept_the_exception(string constraint, string argument) =>
        AnalyzerTestHost.VerifyAsync(
            $$"""
              using System;
              using Serilog.Core;
              abstract class Fault : Exception, IEquatable<Fault> { public abstract bool Equals(Fault other); }
              class C
              {
                  [MessageTemplateFormatMethod("template")]
                  static void Write(string template, params object[] args) { }
                  [MessageTemplateFormatMethod("template")]
                  static void Write<T>(T error, string template, params object[] args) where T : Exception, {{constraint}} { }
                  void M(Fault ex) => Write("{E}", {{argument}});
              }
              """,
            requireSuccessfulCompilation: true);

    [Fact]
    public Task Exception_overload_must_be_an_extension_method_too() => AnalyzerTestHost.VerifyAsync(
        /*lang=csharp*/ """
                        using System;
                        using Serilog;
                        using Serilog.Core;
                        static class Extensions
                        {
                            [MessageTemplateFormatMethod("template")]
                            public static void Failed(this ILogger log, string template, params object[] args) { }
                            [MessageTemplateFormatMethod("template")]
                            public static void Failed(Exception error, string template, params object[] args) { }
                        }
                        class C { void M(ILogger log, Exception ex) => log.Failed("{E}", ex); }
                        """,
        requireSuccessfulCompilation: true);

    [Fact]
    public Task Exception_overload_must_exist_on_the_called_type() => AnalyzerTestHost.VerifyAsync(
        /*lang=csharp*/ """
                        using System;
                        using Serilog.Core;
                        class BaseLog
                        {
                            [MessageTemplateFormatMethod("template")]
                            public void Write(string template, params object[] args) { }
                            [MessageTemplateFormatMethod("template")]
                            protected void Trace(string template, params object[] args) { }
                            [MessageTemplateFormatMethod("template")]
                            protected void Trace(Exception error, string template, params object[] args) { }
                        }
                        class SubLog : BaseLog
                        {
                            [MessageTemplateFormatMethod("template")]
                            public void Write(Exception error, string template, params object[] args) { }
                            void M(BaseLog other, Exception ex)
                            {
                                other.Write("{E}", ex);
                                base.Write("{E}", ex);
                            }
                            class Callback(SubLog owner)
                            {
                                void M(Exception ex) => owner.Trace("{E}", {|AASL0005:ex|});
                            }
                        }
                        """,
        requireSuccessfulCompilation: true);

    [Theory]
    [InlineData("static void M(Exception ex) => Write(\"{E}\", ex);")]
    [InlineData("void M(Exception ex) => Write(\"{E}\", {|AASL0005:ex|});")]
    [InlineData("void M() { static void Local(Exception ex) => Write(\"{E}\", ex); }")]
    [InlineData("Action<Exception> report = ex => Write(\"{E}\", ex);")]
    public Task Unqualified_call_needs_a_callable_exception_overload(string caller) =>
        AnalyzerTestHost.VerifyAsync(
            $$"""
              using System;
              using Serilog.Core;
              class C
              {
                  [MessageTemplateFormatMethod("template")]
                  static void Write(string template, params object[] args) { }
                  [MessageTemplateFormatMethod("template")]
                  void Write(Exception error, string template, params object[] args) { }
                  {{caller}}
              }
              """,
            requireSuccessfulCompilation: true);

    [Fact]
    public Task Exception_parameter_of_a_wrapper_is_not_a_template_value() => AnalyzerTestHost.VerifyAsync(
        /*lang=csharp*/ """
                        using System;
                        using Serilog.Core;
                        static class Wrappers
                        {
                            [MessageTemplateFormatMethod("template")]
                            static void Audit(string template, Exception error, params object[] args) { }
                            [MessageTemplateFormatMethod("template")]
                            static void Audit(Exception error, string template, params object[] args) { }
                            static void M(Exception ex, int id)
                            {
                                Audit("Failed {Id}", ex, id);
                                Audit("Failed {Id} {Other}", ex, id, {|AASL0005:ex|});
                            }
                        }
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
    public Task Contextual_logger_can_be_passed_on_in_another_part() => AnalyzerTestHost.VerifyAsync(
        /*lang=csharp*/ """
                        using Microsoft.Extensions.Logging;
                        class Worker { public Worker(ILogger<Worker> log) { } }
                        partial class Root(ILogger<Worker> log) { }
                        class Outer({|AASL0004:ILogger<Worker>|} log)
                        {
                            class Inner { Worker Create(ILogger<Worker> log) => new Worker(log); }
                        }
                        """,
        additionalSources: [("/0/Root.cs", "partial class Root { Worker Create() => new Worker(log); }")],
        requireSuccessfulCompilation: true);

    [Fact]
    public Task Constructor_outside_a_type_does_not_crash() => AnalyzerTestHost.VerifyAsync(
        /*lang=csharp*/ """
                        using Microsoft.Extensions.Logging;
                        class Other { }
                        namespace N { public C({|AASL0004:ILogger<Other>|} log) { } }
                        """);

    [Fact]
    public Task Contextual_logger_compares_type_arguments() => AnalyzerTestHost.VerifyAsync(
        /*lang=csharp*/ """
                        using Microsoft.Extensions.Logging;
                        class Same<T>(ILogger<Same<T>> log) { }
                        class Closed<T>({|AASL0004:ILogger<Closed<int>>|} log) { }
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

    [Theory]
    [InlineData("""mel.LogInformation("User {Name} has {Count} items", text, missing);""")]
    [InlineData("""mel.LogInformation("User {Name} has {Count} items", missing, text);""")]
    [InlineData("""mel.LogInformation("User {Name} {Kind} {Count}", "admin.", text, missing);""")]
    [InlineData("""mel.LogInformation("User {Name} has {Count} items", $"{id}", missing);""")]
    [InlineData("""mel.LogInformation(5, "User {Name} has {Count} items", text, missing);""")]
    [InlineData("""mel.LogError(ex, "User {Name} has {Count} items", text, missing);""")]
    [InlineData("""nlog.Info("User {Name} has {Count} items", text, missing);""")]
    [InlineData("""mel.LogInformation("User {|AASL0009:{name}|}", text, missing);""")]
    [InlineData("""mel.LogInformation({|AASL0007:$"User {id}"|}, text, missing);""")]
    public Task Value_is_not_mistaken_for_the_template_while_another_is_unresolved(string statement) =>
        AnalyzerTestHost.VerifyAsync(
            $$"""
              using System;
              using Microsoft.Extensions.Logging;
              class C
              {
                  void M(ILogger<C> mel, NLog.Logger nlog, Exception ex, int id, string text)
                  {
                      {{statement}}
                  }
              }
              """);

    // The runtime type of an abstract class is always another one, which often has a ToString().
    [Theory]
    [InlineData("""Log.Information("Connected to {EndPoint}", endPoint);""")]
    [InlineData("""Log.Information("Handling {Shapes}", new[] { shape });""")]
    [InlineData("""LogContext.PushProperty("EndPoint", endPoint);""")]
    [InlineData("""Log.Information("Handling {|AASL0002:{Circle}|}", new Circle());""")]
    public Task Abstract_classes_do_not_need_destructuring(string statement) =>
        AnalyzerTestHost.VerifyAsync(
            $$"""
              using System.Net;
              using Serilog;
              using Serilog.Context;
              abstract class Shape { }
              class Circle : Shape { }
              class C
              {
                  void M(EndPoint endPoint, Shape shape)
                  {
                      {{statement}}
                  }
              }
              """,
            requireSuccessfulCompilation: true);

    [Theory]
    [InlineData("class S(ILogger<Other> log) { Other Create() => new(log); }")]
    [InlineData("""
                class S
                {
                    readonly ILogger<Other> _log;
                    public S(ILogger<Other> log) => _log = log;
                    Other Create() => new Other(_log, 1);
                }
                """)]
    [InlineData("""
                class S
                {
                    readonly ILogger<Other> _log;
                    public S({|AASL0004:ILogger<Other>|} log) => _log = log;
                    Other Create() { _log.LogInformation("Creating"); return new Other(null!); }
                }
                """)]
    public Task Logger_passed_to_a_created_object_is_not_a_mismatch(string type) =>
        AnalyzerTestHost.VerifyAsync(
            $$"""
              #nullable enable
              using Microsoft.Extensions.Logging;
              class Other { public Other(ILogger<Other> log, int id = 0) { } }
              {{type}}
              """,
            requireSuccessfulCompilation: true);

    [Theory]
    [InlineData("Other", "new Other(_log)")]
    [InlineData("Other", "new @Other(_log)")]
    [InlineData("Other", "new \\u004Fther(_log)")]
    [InlineData("Other", "new Other(_log) { }")]
    [InlineData("Other", "new App.Other(_log)")]
    [InlineData("Other", "new global::App.Other(_log)")]
    [InlineData("Other", "new AppAlias::Other(_log)")]
    [InlineData("Other", "new AppAlias.Other(_log)")]
    [InlineData("Other", "new FileAlias(_log)")]
    [InlineData("Other", "new @FileAlias(_log)")]
    [InlineData("Other", "new NamespaceAlias(_log)")]
    [InlineData("Other", "new GlobalAlias(_log)")]
    [InlineData("Other", "(Other)new(_log)")]
    [InlineData("Other.Nested", "new Other.Nested(_log)")]
    [InlineData("Other.Nested", "new FileAlias.Nested(_log)")]
    [InlineData("Other.Nested", "new NestedAlias(_log)")]
    [InlineData("Generic<int>", "new Generic<int>(_log)")]
    [InlineData("Generic<int>", "new App.Generic<int>(_log)")]
    [InlineData("Generic<int>", "new GenericAlias(_log)")]
    [InlineData("Generic<int>.Nested", "new Generic<int>.Nested(_log)")]
    public Task Logger_passed_to_a_created_object_in_another_file_is_not_a_mismatch(string category, string creation) =>
        AnalyzerTestHost.VerifyAsync(
            $$"""
              using Microsoft.Extensions.Logging;
              namespace App
              {
                  public partial class S
                  {
                      private readonly ILogger<{{category}}> _log;
                      public S(ILogger<{{category}}> log) => _log = log;
                  }
                  public class Other
                  {
                      public Other(ILogger<Other> log) { }
                      public class Nested { public Nested(ILogger<Nested> log) { } }
                  }
                  public class Generic<T>
                  {
                      public Generic(ILogger<Generic<T>> log) { }
                      public class Nested { public Nested(ILogger<Nested> log) { } }
                  }
              }
              """,
            additionalSources:
            [
                ("/0/Global.cs", "global using GlobalAlias = App.Other;"),
                (
                    "/0/S.Create.cs",
                    $$"""
                      using AppAlias = App;
                      using FileAlias = App.Other;
                      using NestedAlias = App.Other.Nested;
                      using GenericAlias = App.Generic<int>;
                      namespace App
                      {
                          using NamespaceAlias = Other;
                          public partial class S
                          {
                              public object Unrelated() => new System.Uri("https://example.com");
                              public object Create() => {{creation}};
                          }
                      }
                      """
                )
            ],
            requireSuccessfulCompilation: true);

    // The code does not compile, but the created type is known, as it is while someone is still typing.
    [Theory]
    [InlineData("nint", "new nint(log)")]
    [InlineData("nuint", "new nuint(log)")]
    [InlineData("nint", "new System.IntPtr(log)")]
    [InlineData("System.IntPtr", "new nint(log)")]
    [InlineData("string", "new string(log)")]
    [InlineData("string", "new System.String(log)")]
    [InlineData("int?", "new int?(log)")]
    [InlineData("int?", "new System.Nullable<int>(log)")]
    [InlineData("Other", "new Other(log, )")]
    public Task Logger_passed_to_an_unfinished_creation_is_not_a_mismatch(string category, string creation) =>
        AnalyzerTestHost.VerifyAsync(
            $$"""
              using Microsoft.Extensions.Logging;
              class Other { public Other(ILogger<Other> log, int id) { } }
              class S(ILogger<{{category}}> log) { object Create() => {{creation}}; }
              """);

    [Theory]
    [InlineData("new Unrelated(log)")]
    [InlineData("new Alias(log)")]
    [InlineData("new Elsewhere.Other(log)")]
    public Task Logger_passed_to_an_object_of_another_type_is_a_mismatch(string creation) =>
        AnalyzerTestHost.VerifyAsync(
            $$"""
              using Microsoft.Extensions.Logging;
              using Alias = Unrelated;
              class Other { }
              class Unrelated { public Unrelated(object log) { } }
              namespace Elsewhere { class Other { public Other(object log) { } } }
              class S({|AASL0004:ILogger<Other>|} log) { object Create() => {{creation}}; }
              """,
            requireSuccessfulCompilation: true);
}
