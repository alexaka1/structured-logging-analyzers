using Alexaka1.Analyzers.StructuredLogging.CodeFixes;
using Alexaka1.Analyzers.StructuredLogging.Tests.Infrastructure;

using Microsoft.CodeAnalysis.Text;

using Xunit;

namespace Alexaka1.Analyzers.StructuredLogging.Tests.Fixes;

public sealed class ExceptionArgumentFixTests
{
    [Fact]
    public Task AASL0005_moves_exception_and_removes_hole()
    {
        return AnalyzerTestHost.VerifyFixAsync(
            /*lang=csharp*/ """
                            using System;
                            using Serilog;
                            public static class Program
                            {
                                public static void Main()
                                {
                                    Log.Logger.Information("{One} {Exc}", 1, {|AASL0005:new Exception()|});
                                }
                            }
                            """,
            /*lang=csharp*/ """
                            using System;
                            using Serilog;
                            public static class Program
                            {
                                public static void Main()
                                {
                                    Log.Logger.Information(new Exception(), "{One}", 1);
                                }
                            }
                            """,
            "AASL0005",
            typeof(MoveExceptionArgumentCodeFixProvider));
    }

    [Fact]
    public Task AASL0005_only_exception_argument()
    {
        return AnalyzerTestHost.VerifyFixAsync(
            /*lang=csharp*/ """
                            using System;
                            using Serilog;
                            public static class Program
                            {
                                public static void Main()
                                {
                                    Log.Logger.Error("{Error}", {|AASL0005:new Exception()|});
                                }
                            }
                            """,
            /*lang=csharp*/ """
                            using System;
                            using Serilog;
                            public static class Program
                            {
                                public static void Main()
                                {
                                    Log.Logger.Error(new Exception(), "");
                                }
                            }
                            """,
            "AASL0005",
            typeof(MoveExceptionArgumentCodeFixProvider));
    }

    [Fact]
    public Task AASL0005_microsoft_extensions_logging()
    {
        return AnalyzerTestHost.VerifyFixAsync(
            /*lang=csharp*/ """
                            using System;
                            using Microsoft.Extensions.Logging;
                            class C
                            {
                                void M(ILogger logger, Exception ex)
                                {
                                    logger.LogError("Failed {Op} {Error}", "save", {|AASL0005:ex|});
                                }
                            }
                            """,
            /*lang=csharp*/ """
                            using System;
                            using Microsoft.Extensions.Logging;
                            class C
                            {
                                void M(ILogger logger, Exception ex)
                                {
                                    logger.LogError(ex, "Failed {Op}", "save");
                                }
                            }
                            """,
            "AASL0005",
            typeof(MoveExceptionArgumentCodeFixProvider));
    }

    [Fact]
    public Task AASL0005_microsoft_extensions_logging_two_argument_call()
    {
        return AnalyzerTestHost.VerifyFixAsync(
            /*lang=csharp*/ """
                            using System;
                            using Microsoft.Extensions.Logging;
                            class C
                            {
                                void M(ILogger logger, Exception ex)
                                {
                                    logger.LogError("Failed {Error}", {|AASL0005:ex|});
                                }
                            }
                            """,
            /*lang=csharp*/ """
                            using System;
                            using Microsoft.Extensions.Logging;
                            class C
                            {
                                void M(ILogger logger, Exception ex)
                                {
                                    logger.LogError(ex, "Failed");
                                }
                            }
                            """,
            "AASL0005",
            typeof(MoveExceptionArgumentCodeFixProvider));
    }

    [Fact]
    public Task AASL0005_preserves_event_id()
    {
        return AnalyzerTestHost.VerifyFixAsync(
            /*lang=csharp*/ """
                            using System;
                            using Microsoft.Extensions.Logging;
                            class C
                            {
                                void M(ILogger logger, Exception ex)
                                {
                                    logger.LogError(42, "Failed {Error}", {|AASL0005:ex|});
                                }
                            }
                            """,
            /*lang=csharp*/ """
                            using System;
                            using Microsoft.Extensions.Logging;
                            class C
                            {
                                void M(ILogger logger, Exception ex)
                                {
                                    logger.LogError(42, ex, "Failed");
                                }
                            }
                            """,
            "AASL0005",
            typeof(MoveExceptionArgumentCodeFixProvider));
    }

    [Fact]
    public Task AASL0005_preserves_argument_comments()
    {
        return AnalyzerTestHost.VerifyFixAsync(
            /*lang=csharp*/ """
                            using System;
                            using Microsoft.Extensions.Logging;
                            class C
                            {
                                void M(ILogger logger, Exception ex)
                                {
                                    logger.LogError("Failed {Op} {Error}", "save", /* keep */ {|AASL0005:ex|});
                                }
                            }
                            """,
            /*lang=csharp*/ """
                            using System;
                            using Microsoft.Extensions.Logging;
                            class C
                            {
                                void M(ILogger logger, Exception ex)
                                {
                                    logger.LogError(/* keep */ ex, "Failed {Op}", "save");
                                }
                            }
                            """,
            "AASL0005",
            typeof(MoveExceptionArgumentCodeFixProvider));
    }

    [Fact]
    public Task AASL0005_preserves_trailing_argument_comments()
    {
        return AnalyzerTestHost.VerifyFixAsync(
            /*lang=csharp*/ """
                            using System;
                            using Microsoft.Extensions.Logging;
                            class C
                            {
                                void M(ILogger logger, Exception ex)
                                {
                                    logger.LogError("Failed {Op} {Error}", "save", {|AASL0005:ex|} /* keep */);
                                }
                            }
                            """,
            /*lang=csharp*/ """
                            using System;
                            using Microsoft.Extensions.Logging;
                            class C
                            {
                                void M(ILogger logger, Exception ex)
                                {
                                    logger.LogError(ex /* keep */, "Failed {Op}", "save");
                                }
                            }
                            """,
            "AASL0005",
            typeof(MoveExceptionArgumentCodeFixProvider));
    }

    [Fact]
    public Task AASL0005_preserves_leading_single_line_comments()
    {
        return AnalyzerTestHost.VerifyFixAsync(
            /*lang=csharp*/ """
                            using System;
                            using Microsoft.Extensions.Logging;
                            class C
                            {
                                void M(ILogger logger, Exception ex)
                                {
                                    logger.LogError("Failed {Op} {Error}", "save", // keep
                                        {|AASL0005:ex|});
                                }
                            }
                            """,
            /*lang=csharp*/ """
                            using System;
                            using Microsoft.Extensions.Logging;
                            class C
                            {
                                void M(ILogger logger, Exception ex)
                                {
                                    logger.LogError(// keep
                                        ex, "Failed {Op}", "save");
                                }
                            }
                            """,
            "AASL0005",
            typeof(MoveExceptionArgumentCodeFixProvider));
    }

    [Fact]
    public Task AASL0005_preserves_trailing_single_line_comments()
    {
        return AnalyzerTestHost.VerifyFixAsync(
            /*lang=csharp*/ """
                            using System;
                            using Microsoft.Extensions.Logging;
                            class C
                            {
                                void M(ILogger logger, Exception ex)
                                {
                                    logger.LogError("Failed {Op} {Error}", "save", {|AASL0005:ex|} // keep
                                    );
                                }
                            }
                            """,
            /*lang=csharp*/ """
                            using System;
                            using Microsoft.Extensions.Logging;
                            class C
                            {
                                void M(ILogger logger, Exception ex)
                                {
                                    logger.LogError(// keep
                            ex, "Failed {Op}", "save"
                                    );
                                }
                            }
                            """,
            "AASL0005",
            typeof(MoveExceptionArgumentCodeFixProvider));
    }

    [Theory]
    [InlineData(
        "\"Failed {Op} {Error}\", \"save\", /// keep\n            {|AASL0005:ex|}",
        "/// keep\n            ex, \"Failed {Op}\", \"save\"")]
    [InlineData(
        "\"Failed {Op} {Error}\", \"save\",\n            /// keep\n            {|AASL0005:ex|}",
        "/// keep\n            ex, \"Failed {Op}\", \"save\"")]
    [InlineData(
        "\"Failed {Op} {Error}\", \"save\", /** keep */ {|AASL0005:ex|}",
        "/** keep */ ex, \"Failed {Op}\", \"save\"")]
    [InlineData(
        "\"Failed {Op} {Error}\", \"save\", {|AASL0005:ex|}\n            /// keep\n            ",
        "ex, \"Failed {Op}\", \"save\"\n            /// keep\n            ")]
    [InlineData(
        "\"Failed {Op} {Error}\", \"save\", {|AASL0005:ex|} /** keep */",
        "ex, \"Failed {Op}\", \"save\"/** keep */")]
    [InlineData(
        "\"Failed {Op} {Error}\", \"save\"\n            /* keep */, {|AASL0005:ex|}",
        "/* keep */ ex, \"Failed {Op}\", \"save\"\n")]
    [InlineData(
        "\"Failed {Op} {Error}\", \"save\"\n            // keep\n            , {|AASL0005:ex|}",
        "// keep\n            ex, \"Failed {Op}\", \"save\"\n")]
    [InlineData(
        "\"Failed {Op} {Error}\", \"save\"\n            /// keep\n            , {|AASL0005:ex|}",
        "/// keep\n            ex, \"Failed {Op}\", \"save\"\n")]
    [InlineData(
        "\"Failed {Error}\", /* keep */ args: {|AASL0005:ex|}",
        "/* keep */ ex, \"Failed\"")]
    [InlineData(
        "\"Failed {Error}\", args /* keep */: {|AASL0005:ex|}",
        "/* keep */ ex, \"Failed\"")]
    [InlineData(
        "\"Failed {Error}\", args\n            /* keep */ : {|AASL0005:ex|}",
        "/* keep */ ex, \"Failed\"")]
    [InlineData(
        "\"Failed {Error}\", args: /* keep */ {|AASL0005:ex|}",
        "/* keep */ ex, \"Failed\"")]
    [InlineData(
        "\"Failed {Error}\", args:\n            /* keep */ {|AASL0005:ex|}",
        "/* keep */ ex, \"Failed\"")]
    [InlineData(
        "\"Failed {Error}\", args: /// keep\n            {|AASL0005:ex|}",
        "/// keep\n            ex, \"Failed\"")]
    public Task AASL0005_preserves_comments_in_every_position(string arguments, string fixedArguments)
    {
        return AnalyzerTestHost.VerifyFixAsync(
            Source(arguments),
            Source(fixedArguments),
            "AASL0005",
            typeof(MoveExceptionArgumentCodeFixProvider));

        static string Source(string arguments) =>
            $$"""
              using System;
              using Microsoft.Extensions.Logging;
              class C
              {
                  void M(ILogger logger, Exception ex)
                  {
                      logger.LogError({{arguments}});
                  }
              }
              """;
    }

    [Theory]
    [InlineData("value:\n            /* keep */ in {|AASL0005:ex|}", "/* keep */ in ex")]
    [InlineData("value: in\n            /* keep */ {|AASL0005:ex|}", "in\n            /* keep */ ex")]
    public Task AASL0005_preserves_comments_around_an_in_modifier_once(string argument, string fixedArgument)
    {
        return AnalyzerTestHost.VerifyFixAsync(
            Source("\"Failed {Error}\", " + argument),
            Source(fixedArgument + ", \"Failed\""),
            "AASL0005",
            typeof(MoveExceptionArgumentCodeFixProvider));

        static string Source(string arguments) =>
            $$"""
              using System;
              class Logger
              {
                  [Serilog.Core.MessageTemplateFormatMethod("template")]
                  public void Error<T>(string template, in T value) { }
                  [Serilog.Core.MessageTemplateFormatMethod("template")]
                  public void Error(in Exception exception, string template) { }
              }
              class C
              {
                  void M(Logger logger, Exception ex)
                  {
                      logger.Error({{arguments}});
                  }
              }
              """;
    }

    [Theory]
    [InlineData(
        "\n            \"Failed {Op} {Error}\",\n            \"save\",\n            {|AASL0005:ex|}",
        "\n            ex,\n            \"Failed {Op}\",\n            \"save\"")]
    [InlineData(
        "\n            \"Failed {Op} {Error}\",\n            \"save\",\n            {|AASL0005:ex|}\n        ",
        "\n            ex,\n            \"Failed {Op}\",\n            \"save\"\n        ")]
    [InlineData(
        "\n            1,\n            \"Failed {Op} {Error}\",\n            \"save\",\n            {|AASL0005:ex|}",
        "\n            1,\n            ex,\n            \"Failed {Op}\",\n            \"save\"")]
    [InlineData(
        "\n            \"Failed {Error}\",\n            {|AASL0005:ex|}\n        ",
        "\n            ex,\n            \"Failed\"\n        ")]
    [InlineData(
        "\"Failed {Op} {Error}\",\n            \"save\",\n            {|AASL0005:ex|}",
        "ex, \"Failed {Op}\",\n            \"save\"")]
    [InlineData(
        "\"Failed {Op} {Error}\", \"save\",\n            {|AASL0005:ex|}",
        "ex, \"Failed {Op}\", \"save\"")]
    [InlineData(
        "\n            \"Failed {Op} {Error}\",\n            \"save\", {|AASL0005:ex|}",
        "\n            ex,\n            \"Failed {Op}\",\n            \"save\"")]
    [InlineData(
        "\n            \"Failed {Op} {Error}\",\n            \"save\",\n            // keep\n            {|AASL0005:ex|}",
        "\n            // keep\n            ex,\n            \"Failed {Op}\",\n            \"save\"")]
    [InlineData(
        "\n            \"Failed {Op} {Error}\",\n            \"save\", // keep\n            {|AASL0005:ex|}",
        "\n            // keep\n            ex,\n            \"Failed {Op}\",\n            \"save\"")]
    [InlineData(
        "\n            \"Failed {Op} {Error}\",\n            \"save\",\n            {|AASL0005:ex|} // keep\n        ",
        "\n            // keep\n            ex,\n            \"Failed {Op}\",\n            \"save\"\n        ")]
    [InlineData(
        "\n            \"Failed {Op} {Error}\",\n            \"save\",\n            {|AASL0005:ex|} /* keep */\n        ",
        "\n            ex /* keep */,\n            \"Failed {Op}\",\n            \"save\"\n        ")]
    [InlineData(
        "\n            // template\n            \"Failed {Op} {Error}\",\n            \"save\",\n            {|AASL0005:ex|}",
        "\n            ex,\n            // template\n            \"Failed {Op}\",\n            \"save\"")]
    public Task AASL0005_keeps_the_line_layout(string arguments, string fixedArguments)
    {
        return AnalyzerTestHost.VerifyFixAsync(
            Source(arguments),
            Source(fixedArguments),
            "AASL0005",
            typeof(MoveExceptionArgumentCodeFixProvider));

        static string Source(string arguments) =>
            $$"""
              using System;
              using Microsoft.Extensions.Logging;
              class C
              {
                  void M(ILogger logger, Exception ex)
                  {
                      logger.LogError({{arguments}});
                  }
              }
              """;
    }

    [Theory]
    [InlineData("\r\n")]
    [InlineData("\n")]
    public async Task AASL0005_keeps_tabs_and_line_endings(string lineEnding)
    {
        var updated = await AnalyzerTestHost.RunFixAllAsync(
            SourceText.From(Source("\n\t\t\t\"Failed\",\n\t\t\tex")),
            typeof(MoveExceptionArgumentCodeFixProvider),
            nameof(MoveExceptionArgumentCodeFixProvider));

        Assert.Equal(Source("\n\t\t\tex,\n\t\t\t\"Failed\""), updated?.ToString());

        string Source(string arguments) =>
            $$"""
                  using System;
                  using Microsoft.Extensions.Logging;
                  class C
                  {
                      void M(ILogger logger, Exception ex)
                      {
                          logger.LogError({{arguments}});
                      }
                  }
                  """.ReplaceLineEndings(lineEnding);
    }

    [Fact]
    public Task AASL0005_preserves_unaffected_separator_comments()
    {
        return AnalyzerTestHost.VerifyFixAsync(
            /*lang=csharp*/ """
                            using System;
                            using Microsoft.Extensions.Logging;
                            class C
                            {
                                void M(ILogger logger, Exception ex)
                                {
                                    logger.LogError("Failed {Op} {Error}",/* keep-save */ "save", {|AASL0005:ex|});
                                }
                            }
                            """,
            /*lang=csharp*/ """
                            using System;
                            using Microsoft.Extensions.Logging;
                            class C
                            {
                                void M(ILogger logger, Exception ex)
                                {
                                    logger.LogError(ex, "Failed {Op}",/* keep-save */ "save");
                                }
                            }
                            """,
            "AASL0005",
            typeof(MoveExceptionArgumentCodeFixProvider));
    }

    [Fact]
    public Task AASL0005_interpolated_template_moves_exception_only()
    {
        return AnalyzerTestHost.VerifyFixAsync(
            /*lang=csharp*/ """
                            using System;
                            using Serilog;
                            public static class Program
                            {
                                public static void Main()
                                {
                                    Log.Logger.Information({|AASL0007:$"{DateTime.Now} {{Error}}"|}, {|AASL0005:new Exception()|});
                                }
                            }
                            """,
            /*lang=csharp*/ """
                            using System;
                            using Serilog;
                            public static class Program
                            {
                                public static void Main()
                                {
                                    Log.Logger.Information(new Exception(), $"{DateTime.Now} {{Error}}");
                                }
                            }
                            """,
            "AASL0005",
            typeof(MoveExceptionArgumentCodeFixProvider));
    }

    [Fact]
    public Task AASL0005_nlog()
    {
        return AnalyzerTestHost.VerifyFixAsync(
            /*lang=csharp*/ """
                            using System;
                            using NLog;
                            class C
                            {
                                void M(Logger logger, Exception ex)
                                {
                                    logger.Error("Failed {Op} {Error}", "save", {|AASL0005:ex|});
                                }
                            }
                            """,
            /*lang=csharp*/ """
                            using System;
                            using NLog;
                            class C
                            {
                                void M(Logger logger, Exception ex)
                                {
                                    logger.Error(ex, "Failed {Op}", "save");
                                }
                            }
                            """,
            "AASL0005",
            typeof(MoveExceptionArgumentCodeFixProvider));
    }

    [Fact]
    public Task AASL0005_occupied_exception_slot_has_no_fix()
    {
        return AnalyzerTestHost.VerifyNoFixAsync(
            /*lang=csharp*/ """
                            using System;
                            using Serilog;
                            public static class Program
                            {
                                public static void Main()
                                {
                                    var ex = new Exception();
                                    var otherEx = new Exception();
                                    Log.Logger.Information(ex, "{One} {OtherException}", 1, {|AASL0005:otherEx|});
                                }
                            }
                            """,
            "AASL0005",
            typeof(MoveExceptionArgumentCodeFixProvider));
    }

    [Fact]
    public Task AASL0005_later_named_serilog_exception_slot_has_no_fix()
    {
        return AnalyzerTestHost.VerifyNoFixAsync(
            /*lang=csharp*/ """
                            using System;
                            using Serilog;
                            public static class Program
                            {
                                public static void Main()
                                {
                                    var ex1 = new Exception();
                                    var ex2 = new Exception();
                                    Log.Error(messageTemplate: "{P}", propertyValue: {|AASL0005:ex1|}, exception: ex2);
                                }
                            }
                            """,
            "AASL0005",
            typeof(MoveExceptionArgumentCodeFixProvider));
    }

    [Fact]
    public Task AASL0005_later_named_microsoft_exception_slot_has_no_fix()
    {
        return AnalyzerTestHost.VerifyNoFixAsync(
            /*lang=csharp*/ """
                            using System;
                            using Microsoft.Extensions.Logging;
                            class C
                            {
                                void M(ILogger logger, Exception ex1, Exception ex2)
                                {
                                    logger.LogError(message: "{P}", args: {|AASL0005:ex1|}, exception: ex2);
                                }
                            }
                            """,
            "AASL0005",
            typeof(MoveExceptionArgumentCodeFixProvider));
    }

    [Fact]
    public Task AASL0005_earlier_named_serilog_exception_argument_has_no_fix()
    {
        return AnalyzerTestHost.VerifyNoFixAsync(
            /*lang=csharp*/ """
                            using System;
                            using Serilog;
                            public static class Program
                            {
                                public static void Main()
                                {
                                    var ex = new Exception();
                                    Log.Error(propertyValue: {|AASL0005:ex|}, messageTemplate: "{P}");
                                }
                            }
                            """,
            "AASL0005",
            typeof(MoveExceptionArgumentCodeFixProvider));
    }

    [Fact]
    public Task AASL0005_earlier_named_microsoft_exception_argument_has_no_fix()
    {
        return AnalyzerTestHost.VerifyNoFixAsync(
            /*lang=csharp*/ """
                            using System;
                            using Microsoft.Extensions.Logging;
                            class C
                            {
                                void M(ILogger logger, Exception ex)
                                {
                                    logger.LogError(args: {|AASL0005:ex|}, message: "{P}");
                                }
                            }
                            """,
            "AASL0005",
            typeof(MoveExceptionArgumentCodeFixProvider));
    }

    [Fact]
    public Task AASL0005_occupied_microsoft_exception_slot_has_no_fix()
    {
        return AnalyzerTestHost.VerifyNoFixAsync(
            /*lang=csharp*/ """
                            using System;
                            using Microsoft.Extensions.Logging;
                            class C
                            {
                                void M(ILogger logger, Exception ex, Exception otherEx)
                                {
                                    logger.LogError(ex, "Failed {Op} {Error}", "save", {|AASL0005:otherEx|});
                                }
                            }
                            """,
            "AASL0005",
            typeof(MoveExceptionArgumentCodeFixProvider));
    }

    [Fact]
    public Task AASL0005_nlog_concrete_logger_array_overload_moves_exception_and_removes_hole()
    {
        // NLog 5.5.1 binds Info(string, params object[]).
        // NLog 6 `params ReadOnlySpan<object?>` code fixes are covered in PackageAndPerformanceTests.
        return AnalyzerTestHost.VerifyFixAsync(
            /*lang=csharp*/ """
                            using System;
                            using NLog;
                            class C
                            {
                                void M(Logger logger, Exception ex)
                                {
                                    logger.Info("{A} {B} {C} {D}", 1, 2, 3, {|AASL0005:ex|});
                                }
                            }
                            """,
            /*lang=csharp*/ """
                            using System;
                            using NLog;
                            class C
                            {
                                void M(Logger logger, Exception ex)
                                {
                                    logger.Info(ex, "{A} {B} {C}", 1, 2, 3);
                                }
                            }
                            """,
            "AASL0005",
            typeof(MoveExceptionArgumentCodeFixProvider));
    }

    [Fact]
    public Task AASL0005_positional_exception_in_middle_has_no_fix()
    {
        return AnalyzerTestHost.VerifyNoFixAsync(
            /*lang=csharp*/ """
                            using System;
                            using NLog;
                            class C
                            {
                                void M(Logger logger, Exception ex)
                                {
                                    logger.Info("{|AASL0008:{0}|} {|AASL0008:{1}|} {|AASL0008:{2}|} {|AASL0008:{3}|}", 1, {|AASL0005:ex|}, 2, 3);
                                }
                            }
                            """,
            "AASL0005",
            typeof(MoveExceptionArgumentCodeFixProvider));
    }

    [Fact]
    public Task AASL0005_positional_reordered_exception_has_no_fix()
    {
        return AnalyzerTestHost.VerifyNoFixAsync(
            /*lang=csharp*/ """
                            using System;
                            using NLog;
                            class C
                            {
                                void M(Logger logger, Exception ex)
                                {
                                    logger.Info("{|AASL0008:{1}|} {|AASL0008:{0}|}", 1, {|AASL0005:ex|});
                                }
                            }
                            """,
            "AASL0005",
            typeof(MoveExceptionArgumentCodeFixProvider));
    }

    [Fact]
    public Task AASL0005_positional_trailing_exception_moves_and_removes_hole()
    {
        return AnalyzerTestHost.VerifyFixAsync(
            /*lang=csharp*/ """
                            using System;
                            using NLog;
                            class C
                            {
                                void M(Logger logger, Exception ex)
                                {
                                    logger.Info("{|AASL0008:{0}|} {|AASL0008:{1}|} {|AASL0008:{2}|}", 1, 2, {|AASL0005:ex|});
                                }
                            }
                            """,
            /*lang=csharp*/ """
                            using System;
                            using NLog;
                            class C
                            {
                                void M(Logger logger, Exception ex)
                                {
                                    logger.Info(ex, "{0} {1}", 1, 2);
                                }
                            }
                            """,
            "AASL0005",
            typeof(MoveExceptionArgumentCodeFixProvider));
    }

    [Fact]
    public Task AASL0005_concatenated_literal_boundary_keeps_valid_syntax()
    {
        return AnalyzerTestHost.VerifyFixAsync(
            /*lang=csharp*/ """
                            using System;
                            using NLog;
                            class C
                            {
                                void M(Logger logger, Exception ex)
                                {
                                    logger.Info(("{|AASL0008:{0}|} {|AASL0008:{1}|} {|AASL0008:{2}|} ") + "{|AASL0008:{3}|}", 1, 2, 3, {|AASL0005:ex|});
                                }
                            }
                            """,
            /*lang=csharp*/ """
                            using System;
                            using NLog;
                            class C
                            {
                                void M(Logger logger, Exception ex)
                                {
                                    logger.Info(ex, ("{0} {1} {2} ") + "", 1, 2, 3);
                                }
                            }
                            """,
            "AASL0005",
            typeof(MoveExceptionArgumentCodeFixProvider));
    }

    [Fact]
    public Task AASL0005_hole_split_across_concatenation_has_no_fix()
    {
        return AnalyzerTestHost.VerifyNoFixAsync(
            /*lang=csharp*/ """
                            using System;
                            using NLog;
                            class C
                            {
                                void M(Logger logger, Exception ex)
                                {
                                    logger.Info("{A} {" + "Error}", 1, {|AASL0005:ex|});
                                }
                            }
                            """,
            "AASL0005",
            typeof(MoveExceptionArgumentCodeFixProvider));
    }

    [Fact]
    public Task AASL0005_constant_named_template_with_aligned_hole_has_no_fix()
    {
        return AnalyzerTestHost.VerifyNoFixAsync(
            /*lang=csharp*/ """
                            using System;
                            using NLog;
                            class C
                            {
                                void M(Logger logger, Exception ex)
                                {
                                    const string Message = "{A} {Error} {B} {C}";
                                    logger.Info(Message, 1, {|AASL0005:ex|}, 2, 3);
                                }
                            }
                            """,
            "AASL0005",
            typeof(MoveExceptionArgumentCodeFixProvider));
    }

    [Fact]
    public Task AASL0005_exception_referencing_out_var_declared_in_earlier_argument_has_no_fix()
    {
        return AnalyzerTestHost.VerifyNoFixAsync(
            /*lang=csharp*/ """
                            using System;
                            using NLog;
                            class C
                            {
                                static bool Try(out Exception ex) { ex = new Exception(); return true; }

                                void M(Logger logger)
                                {
                                    logger.Info("{A} {B} {C} {D}", Try(out var ex), 2, 3, {|AASL0005:ex|});
                                }
                            }
                            """,
            "AASL0005",
            typeof(MoveExceptionArgumentCodeFixProvider));
    }

    [Fact]
    public Task AASL0005_mixed_template_remaining_mixed_moves_exception_and_removes_hole()
    {
        return AnalyzerTestHost.VerifyFixAsync(
            /*lang=csharp*/ """
                            using System;
                            using Microsoft.Extensions.Logging;
                            class C
                            {
                                void M(ILogger logger, Exception ex)
                                {
                                    logger.LogError("{UserId} {0} {Error}", 1, 2, {|AASL0005:ex|});
                                }
                            }
                            """,
            /*lang=csharp*/ """
                            using System;
                            using Microsoft.Extensions.Logging;
                            class C
                            {
                                void M(ILogger logger, Exception ex)
                                {
                                    logger.LogError(ex, "{UserId} {0}", 1, 2);
                                }
                            }
                            """,
            "AASL0005",
            typeof(MoveExceptionArgumentCodeFixProvider));
    }

    [Fact]
    public Task AASL0005_mixed_template_becoming_invalid_positional_has_no_fix()
    {
        return AnalyzerTestHost.VerifyNoFixAsync(
            /*lang=csharp*/ """
                            using System;
                            using Microsoft.Extensions.Logging;
                            class C
                            {
                                void M(ILogger logger, Exception ex)
                                {
                                    logger.LogError("{Error} {1}", {|AASL0005:ex|}, 1);
                                }
                            }
                            """,
            "AASL0005",
            typeof(MoveExceptionArgumentCodeFixProvider));
    }

    [Fact]
    public Task AASL0005_source_defined_logger_extensions_removes_aligned_hole()
    {
        var references = NuGetPackageResolver.GetReferences();
        return AnalyzerTestHost.VerifyFixAsync(
            /*lang=csharp*/ """
                            using System;
                            using Microsoft.Extensions.Logging;
                            namespace Microsoft.Extensions.Logging
                            {
                                public interface ILogger { }
                                public static class LoggerExtensions
                                {
                                    public static void LogError(this ILogger logger, string message, params object[] args) { }
                                    public static void LogError(this ILogger logger, Exception exception, string message, params object[] args) { }
                                }
                            }
                            class C
                            {
                                void M(ILogger logger, Exception ex)
                                {
                                    logger.LogError("{|AASL0008:{0}|} {|AASL0008:{1}|}", 1, {|AASL0005:ex|});
                                }
                            }
                            """,
            /*lang=csharp*/ """
                            using System;
                            using Microsoft.Extensions.Logging;
                            namespace Microsoft.Extensions.Logging
                            {
                                public interface ILogger { }
                                public static class LoggerExtensions
                                {
                                    public static void LogError(this ILogger logger, string message, params object[] args) { }
                                    public static void LogError(this ILogger logger, Exception exception, string message, params object[] args) { }
                                }
                            }
                            class C
                            {
                                void M(ILogger logger, Exception ex)
                                {
                                    logger.LogError(ex, "{0}", 1);
                                }
                            }
                            """,
            "AASL0005",
            typeof(MoveExceptionArgumentCodeFixProvider),
            references: references);
    }

    [Fact]
    public Task AASL0005_existing_out_local_in_earlier_argument_has_no_fix()
    {
        return AnalyzerTestHost.VerifyNoFixAsync(
            /*lang=csharp*/ """
                            using System;
                            using NLog;
                            class C
                            {
                                static bool Try(out Exception ex) { ex = new Exception(); return true; }

                                void M(Logger logger)
                                {
                                    Exception ex;
                                    logger.Info("{A} {B} {C} {Error}", Try(out ex), 2, 3, {|AASL0005:ex|});
                                }
                            }
                            """,
            "AASL0005",
            typeof(MoveExceptionArgumentCodeFixProvider));
    }

    [Fact]
    public Task AASL0005_mixed_template_becoming_reordered_positional_has_no_fix()
    {
        return AnalyzerTestHost.VerifyNoFixAsync(
            /*lang=csharp*/ """
                            #nullable enable
                            using System;
                            using Serilog;
                            class C
                            {
                                void M(ILogger logger, Exception? ex)
                                {
                                    logger.Error("{1} {0} {Error}", 1, 2, {|AASL0005:ex!|});
                                }
                            }
                            """,
            "AASL0005",
            typeof(MoveExceptionArgumentCodeFixProvider));
    }

    [Fact]
    public Task AASL0005_mixed_template_becoming_sequential_positional_moves_exception()
    {
        return AnalyzerTestHost.VerifyFixAsync(
            /*lang=csharp*/ """
                            using System;
                            using Microsoft.Extensions.Logging;
                            class C
                            {
                                void M(ILogger logger, Exception ex)
                                {
                                    logger.LogError("{Error} {0}", {|AASL0005:ex|}, 1);
                                }
                            }
                            """,
            /*lang=csharp*/ """
                            using System;
                            using Microsoft.Extensions.Logging;
                            class C
                            {
                                void M(ILogger logger, Exception ex)
                                {
                                    logger.LogError(ex, "{0}", 1);
                                }
                            }
                            """,
            "AASL0005",
            typeof(MoveExceptionArgumentCodeFixProvider));
    }

    [Fact]
    public Task AASL0005_emptying_single_line_raw_string_replaces_with_empty_literal()
    {
        return AnalyzerTestHost.VerifyFixAsync(
            /*lang=csharp*/ """"
                            using System;
                            using NLog;
                            class C
                            {
                                void M(Logger logger, Exception ex)
                                {
                                    logger.Info("{A} {B} {C} " + """{Error}""", 1, 2, 3, {|AASL0005:ex|});
                                }
                            }
                            """",
            /*lang=csharp*/ """"
                            using System;
                            using NLog;
                            class C
                            {
                                void M(Logger logger, Exception ex)
                                {
                                    logger.Info(ex, "{A} {B} {C} " + "", 1, 2, 3);
                                }
                            }
                            """",
            "AASL0005",
            typeof(MoveExceptionArgumentCodeFixProvider));
    }

    [Fact]
    public Task AASL0005_named_remaining_parameter_breaking_overload_has_no_fix()
    {
        return AnalyzerTestHost.VerifyNoFixAsync(
            /*lang=csharp*/ """
                            #nullable enable
                            using System;
                            using Serilog;
                            class C
                            {
                                void M(ILogger logger, Exception? ex)
                                {
                                    logger.Error("{Error} {User}", {|AASL0005:ex!|}, propertyValue1: 1);
                                }
                            }
                            """,
            "AASL0005",
            typeof(MoveExceptionArgumentCodeFixProvider));
    }

    [Fact]
    public Task AASL0005_explicit_generic_arity_mismatch_has_no_fix()
    {
        return AnalyzerTestHost.VerifyNoFixAsync(
            /*lang=csharp*/ """
                            #nullable enable
                            using System;
                            using Serilog;
                            class C
                            {
                                void M(ILogger logger, Exception? ex)
                                {
                                    logger.Error<Exception>("{Error}", {|AASL0005:ex!|});
                                }
                            }
                            """,
            "AASL0005",
            typeof(MoveExceptionArgumentCodeFixProvider));
    }

    [Fact]
    public Task AASL0005_reordered_named_arguments_removes_bound_hole()
    {
        return AnalyzerTestHost.VerifyFixAsync(
            /*lang=csharp*/ """
                            #nullable enable
                            using System;
                            using Serilog;
                            class C
                            {
                                void M(ILogger logger, Exception? ex)
                                {
                                    logger.Error("{A} {B} {Error}", propertyValue2: {|AASL0005:ex!|}, propertyValue0: 1, propertyValue1: 2);
                                }
                            }
                            """,
            /*lang=csharp*/ """
                            #nullable enable
                            using System;
                            using Serilog;
                            class C
                            {
                                void M(ILogger logger, Exception? ex)
                                {
                                    logger.Error(ex!, "{A} {B}", propertyValue0: 1, propertyValue1: 2);
                                }
                            }
                            """,
            "AASL0005",
            typeof(MoveExceptionArgumentCodeFixProvider));
    }

    [Fact]
    public Task AASL0005_conditional_access_moves_exception_and_removes_hole()
    {
        return AnalyzerTestHost.VerifyFixAsync(
            /*lang=csharp*/ """
                            #nullable enable
                            using System;
                            using Microsoft.Extensions.Logging;
                            class C
                            {
                                void M(ILogger? logger, Exception ex)
                                {
                                    logger?.LogError("Fail {A} {Error}", 1, {|AASL0005:ex|});
                                }
                            }
                            """,
            /*lang=csharp*/ """
                            #nullable enable
                            using System;
                            using Microsoft.Extensions.Logging;
                            class C
                            {
                                void M(ILogger? logger, Exception ex)
                                {
                                    logger?.LogError(ex, "Fail {A}", 1);
                                }
                            }
                            """,
            "AASL0005",
            typeof(MoveExceptionArgumentCodeFixProvider));
    }

    [Fact]
    public Task AASL0005_chained_conditional_access_moves_exception_and_removes_hole()
    {
        return AnalyzerTestHost.VerifyFixAsync(
            /*lang=csharp*/ """
                            #nullable enable
                            using System;
                            using Serilog;
                            class C
                            {
                                void M(ILogger? logger, Exception ex)
                                {
                                    logger?.ForContext<C>().Error("Fail {A} {Error}", 1, {|AASL0005:ex|});
                                }
                            }
                            """,
            /*lang=csharp*/ """
                            #nullable enable
                            using System;
                            using Serilog;
                            class C
                            {
                                void M(ILogger? logger, Exception ex)
                                {
                                    logger?.ForContext<C>().Error(ex, "Fail {A}", 1);
                                }
                            }
                            """,
            "AASL0005",
            typeof(MoveExceptionArgumentCodeFixProvider));
    }

    [Fact]
    public Task AASL0005_nlog_plain_message_moves_exception()
    {
        return AnalyzerTestHost.VerifyFixAsync(
            /*lang=csharp*/ """
                            using System;
                            using NLog;
                            class C
                            {
                                void M(Logger logger, Exception ex)
                                {
                                    logger.Error("Something failed", {|AASL0005:ex|});
                                }
                            }
                            """,
            /*lang=csharp*/ """
                            using System;
                            using NLog;
                            class C
                            {
                                void M(Logger logger, Exception ex)
                                {
                                    logger.Error(ex, "Something failed");
                                }
                            }
                            """,
            "AASL0005",
            typeof(MoveExceptionArgumentCodeFixProvider));
    }

    [Fact]
    public Task AASL0005_nlog_single_hole_moves_exception_and_removes_hole()
    {
        return AnalyzerTestHost.VerifyFixAsync(
            /*lang=csharp*/ """
                            using System;
                            using NLog;
                            class C
                            {
                                void M(Logger logger, Exception ex)
                                {
                                    logger.Error("Failed {Error}", {|AASL0005:ex|});
                                }
                            }
                            """,
            /*lang=csharp*/ """
                            using System;
                            using NLog;
                            class C
                            {
                                void M(Logger logger, Exception ex)
                                {
                                    logger.Error(ex, "Failed");
                                }
                            }
                            """,
            "AASL0005",
            typeof(MoveExceptionArgumentCodeFixProvider));
    }
}
