using Alexaka1.Analyzers.StructuredLogging.Tests.Infrastructure;

using Xunit;

namespace Alexaka1.Analyzers.StructuredLogging.Tests.Rules;

public sealed class NamingAnalyzerTests
{
    [Fact]
    public Task Constant_interpolated_text_reports_template_hole()
    {
        return AnalyzerTestHost.VerifyAsync(
            /*lang=csharp*/ """
                            using Serilog;
                            public static class Program
                            {
                                public static void Main()
                                {
                                    Log.Logger.Information($"user {|AASL0009:{{userId}}|}");
                                }
                            }
                            """);
    }

    [Fact]
    public Task Pascal_invalid()
    {
        return AnalyzerTestHost.VerifyAsync( /*lang=csharp*/ """
                                                             using Serilog;
                                                             public static class Program
                                                             {
                                                                 public static void Main()
                                                                 {
                                                                     Log.Logger.Information("{|AASL0009:{myProperty}|}", 1);
                                                                 }
                                                             }
                                                             """);
    }

    [Fact]
    public Task Pascal_valid()
    {
        return AnalyzerTestHost.VerifyAsync( /*lang=csharp*/ """
                                                             using Serilog;
                                                             public static class Program
                                                             {
                                                                 public static void Main()
                                                                 {
                                                                     Log.Logger.Information("{MyProperty}", 1);
                                                                 }
                                                             }
                                                             """);
    }

    [Fact]
    public Task Naming_does_not_suggest_positional_names()
    {
        return AnalyzerTestHost.VerifyAsync( /*lang=csharp*/ """
                                                             using Serilog;
                                                             static class C
                                                             {
                                                                 static void M()
                                                                 {
                                                                     Log.Information("{ 0}", 1);
                                                                     Log.Information("{_0}", 1);
                                                                     Log.Information("{0_}", 1);
                                                                 }
                                                             }
                                                             """);
    }

    [Fact]
    public Task Destructured_valid()
    {
        return AnalyzerTestHost.VerifyAsync( /*lang=csharp*/ """
                                                             using Serilog;
                                                             public static class Program
                                                             {
                                                                 public static void Main()
                                                                 {
                                                                     Log.Logger.Information("{@MyProperty}", 1);
                                                                 }
                                                             }
                                                             """);
    }

    [Fact]
    public Task Dot_in_name()
    {
        return AnalyzerTestHost.VerifyAsync( /*lang=csharp*/ """
                                                             using Serilog;
                                                             public static class Program
                                                             {
                                                                 public static void Main()
                                                                 {
                                                                     Log.Logger.Information("{|AASL0009:{My.Property}|}", 1);
                                                                 }
                                                             }
                                                             """);
    }

    [Fact]
    public Task Space_in_name()
    {
        return AnalyzerTestHost.VerifyAsync( /*lang=csharp*/ """
                                                             using Serilog;
                                                             public static class Program
                                                             {
                                                                 public static void Main()
                                                                 {
                                                                     Log.Logger.Information("{|AASL0009:{My Property}|}", 1);
                                                                 }
                                                             }
                                                             """);
    }

    [Fact]
    public Task Elastic_naming()
    {
        return AnalyzerTestHost.VerifyAsync(
            /*lang=csharp*/ """
                            using Serilog;
                            public static class Program
                            {
                                public static void Main()
                                {
                                    Log.Logger.Information("{|AASL0009:{myProperty}|}", 1);
                                }
                            }
                            """,
            editorConfig: "dotnet_code_quality.AASL.property_naming = elastic_naming");
    }

    [Fact]
    public Task Camel_case_template_property()
    {
        return AnalyzerTestHost.VerifyAsync(
            /*lang=csharp*/ """
                            using Serilog;
                            public static class Program
                            {
                                public static void Main()
                                {
                                    Log.Logger.Information("{myProperty}", 1);
                                }
                            }
                            """,
            editorConfig: "dotnet_code_quality.AASL.property_naming = camel_case");
    }

    [Fact]
    public Task Unprefixed_editorconfig_keys_are_ignored()
    {
        return AnalyzerTestHost.VerifyAsync(
            /*lang=csharp*/ """
                            using Serilog;
                            public static class Program
                            {
                                public static void Main()
                                {
                                    Log.Logger.Information("{|AASL0009:{myProperty}|}", 1);
                                }
                            }
                            """,
            editorConfig: "structured_logging_property_naming = camel_case");
    }

    [Fact]
    public Task Elastic_naming_rule_scoped_key()
    {
        return AnalyzerTestHost.VerifyAsync(
            /*lang=csharp*/ """
                            using Serilog;
                            public static class Program
                            {
                                public static void Main()
                                {
                                    Log.Logger.Information("{|AASL0009:{myProperty}|}", 1);
                                }
                            }
                            """,
            editorConfig: "dotnet_code_quality.AASL0009.property_naming = elastic_naming");
    }

    [Fact]
    public Task Rule_scoped_naming_wins_over_prefix_and_stays_isolated()
    {
        return AnalyzerTestHost.VerifyAsync(
            /*lang=csharp*/ """
                            using Serilog;
                            using Serilog.Context;
                            public static class Program
                            {
                                public static void Main()
                                {
                                    Log.Logger.Information("{myProperty}", 1);
                                    Log.Logger.Information("{|AASL0009:{my_property}|}", 2);
                                    LogContext.PushProperty("my_property", 3);
                                    LogContext.PushProperty({|AASL0010:"myProperty"|}, 4);
                                }
                            }
                            """,
            editorConfig: /*lang=editorconfig*/ """
                                                dotnet_code_quality.AASL.property_naming = pascal_case
                                                dotnet_code_quality.AASL0009.property_naming = camel_case
                                                dotnet_code_quality.AASL0010.property_naming = snake_case
                                                """);
    }

    [Fact]
    public Task Pascal_case_rule_scoped_template_naming_wins_over_prefix()
    {
        return AnalyzerTestHost.VerifyAsync(
            /*lang=csharp*/ """
                            using Serilog;
                            public static class Program
                            {
                                public static void Main()
                                {
                                    Log.Logger.Information("{MyProperty}", 1);
                                }
                            }
                            """,
            editorConfig: /*lang=editorconfig*/ """
                                                dotnet_code_quality.AASL.property_naming = snake_case
                                                dotnet_code_quality.AASL0009.property_naming = pascal_case
                                                """);
    }

    [Fact]
    public Task Pascal_case_rule_scoped_context_naming_wins_over_prefix()
    {
        return AnalyzerTestHost.VerifyAsync(
            /*lang=csharp*/ """
                            using Serilog.Context;
                            public static class Program
                            {
                                public static void Main()
                                {
                                    LogContext.PushProperty("MyProperty", 1);
                                }
                            }
                            """,
            editorConfig: /*lang=editorconfig*/ """
                                                dotnet_code_quality.AASL.property_naming = snake_case
                                                dotnet_code_quality.AASL0010.property_naming = pascal_case
                                                """);
    }

    [Fact]
    public Task Pascal_case_prefix_naming_is_honored()
    {
        return AnalyzerTestHost.VerifyAsync(
            /*lang=csharp*/ """
                            using Serilog;
                            using Serilog.Context;
                            public static class Program
                            {
                                public static void Main()
                                {
                                    Log.Logger.Information("{MyProperty}", 1);
                                    LogContext.PushProperty("MyProperty", 2);
                                }
                            }
                            """,
            editorConfig: "dotnet_code_quality.AASL.property_naming = pascal_case");
    }

    [Fact]
    public Task Invalid_rule_scoped_naming_falls_back_to_prefix()
    {
        return AnalyzerTestHost.VerifyAsync(
            /*lang=csharp*/ """
                            using Serilog;
                            using Serilog.Context;
                            public static class Program
                            {
                                public static void Main()
                                {
                                    Log.Logger.Information("{myProperty}", 1);
                                    LogContext.PushProperty("myProperty", 2);
                                }
                            }
                            """,
            editorConfig: /*lang=editorconfig*/ """
                                                dotnet_code_quality.AASL.property_naming = camel_case
                                                dotnet_code_quality.AASL0009.property_naming = invalid
                                                dotnet_code_quality.AASL0010.property_naming = invalid
                                                """);
    }

    [Fact]
    public Task Invalid_prefix_naming_does_not_mask_rule_scoped_naming()
    {
        return AnalyzerTestHost.VerifyAsync(
            /*lang=csharp*/ """
                            using Serilog;
                            using Serilog.Context;
                            public static class Program
                            {
                                public static void Main()
                                {
                                    Log.Logger.Information("{myProperty}", 1);
                                    LogContext.PushProperty("myProperty", 2);
                                }
                            }
                            """,
            editorConfig: /*lang=editorconfig*/ """
                                                dotnet_code_quality.AASL.property_naming = invalid
                                                dotnet_code_quality.AASL0009.property_naming = camel_case
                                                dotnet_code_quality.AASL0010.property_naming = camel_case
                                                """);
    }

    [Fact]
    public Task Ignored_regex()
    {
        return AnalyzerTestHost.VerifyAsync(
            /*lang=csharp*/ """
                            using Serilog;
                            public static class Program
                            {
                                public static void Main()
                                {
                                    Log.Logger.Information("{MY_IGNORED.Property_}", 1);
                                }
                            }
                            """,
            editorConfig: "dotnet_code_quality.AASL.ignored_properties_regex = MY_.*");
    }

    [Fact]
    public Task Rule_scoped_ignored_regex_wins_over_prefix_and_stays_isolated()
    {
        return AnalyzerTestHost.VerifyAsync(
            /*lang=csharp*/ """
                            using Serilog;
                            using Serilog.Context;
                            public static class Program
                            {
                                public static void Main()
                                {
                                    Log.Logger.Information("{Template_name}", 1);
                                    Log.Logger.Information("{|AASL0009:{Prefix_name}|}", 2);
                                    LogContext.PushProperty("Context_name", 3);
                                    LogContext.PushProperty({|AASL0010:"Prefix_name"|}, 4);
                                }
                            }
                            """,
            editorConfig: /*lang=editorconfig*/ """
                                                dotnet_code_quality.AASL.ignored_properties_regex = ^Prefix
                                                dotnet_code_quality.AASL0009.ignored_properties_regex = ^Template
                                                dotnet_code_quality.AASL0010.ignored_properties_regex = ^Context
                                                """);
    }

    [Fact]
    public Task Invalid_rule_scoped_ignored_regex_falls_through_to_prefix()
    {
        return AnalyzerTestHost.VerifyAsync(
            /*lang=csharp*/ """
                            using Serilog;
                            using Serilog.Context;
                            public static class Program
                            {
                                public static void Main()
                                {
                                    Log.Logger.Information("{Prefix_name}", 1);
                                    LogContext.PushProperty("Prefix_name", 2);
                                }
                            }
                            """,
            editorConfig: /*lang=editorconfig*/ """
                                                dotnet_code_quality.AASL.ignored_properties_regex = ^Prefix
                                                dotnet_code_quality.AASL0009.ignored_properties_regex = (
                                                dotnet_code_quality.AASL0010.ignored_properties_regex = (
                                                """);
    }

    [Fact]
    public Task Invalid_rule_scoped_and_prefix_ignored_regexes_match_nothing()
    {
        return AnalyzerTestHost.VerifyAsync(
            /*lang=csharp*/ """
                            using Serilog;
                            using Serilog.Context;
                            public static class Program
                            {
                                public static void Main()
                                {
                                    Log.Logger.Information("{|AASL0009:{Prefix_name}|}", 1);
                                    LogContext.PushProperty({|AASL0010:"Prefix_name"|}, 2);
                                }
                            }
                            """,
            editorConfig: /*lang=editorconfig*/ """
                                                dotnet_code_quality.AASL.ignored_properties_regex = *
                                                dotnet_code_quality.AASL0009.ignored_properties_regex = (
                                                dotnet_code_quality.AASL0010.ignored_properties_regex = (
                                                """);
    }

    [Fact]
    public Task Ignored_regex_still_ignores_repeated_property_names()
    {
        return AnalyzerTestHost.VerifyAsync(
            /*lang=csharp*/ """
                            using Serilog;
                            public static class Program
                            {
                                public static void Main()
                                {
                                    Log.Logger.Information("{MY_IGNORED}", 1);
                                    Log.Logger.Information("{MY_IGNORED}", 2);
                                    Log.Logger.Information("{MY_IGNORED}", 3);
                                }
                            }
                            """,
            editorConfig: "dotnet_code_quality.AASL.ignored_properties_regex = MY_.*");
    }

    [Fact]
    public async Task Timed_out_ignored_regex_does_not_throw()
    {
        var propertyName = new string('a', 5_000) + "b";
        var source = $$"""
                       using Serilog;
                       public static class Program
                       {
                           public static void Main()
                           {
                               Log.Logger.Information("{{{propertyName}}}", 1);
                           }
                       }
                       """;

        var outcome = await AnalyzerTestHost.AnalyzeAsync(
            source,
            editorConfig: "dotnet_code_quality.AASL.ignored_properties_regex = (a+)+$",
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.Contains(outcome.Diagnostics, d => d.Id == "AASL0009");
    }

    [Fact]
    public async Task Timed_out_rule_scoped_ignored_regex_does_not_fall_through_to_prefix()
    {
        var propertyName = new string('a', 5_000) + "b";
        var source = $$"""
                       using Serilog;
                       public static class Program
                       {
                           public static void Main()
                           {
                               Log.Logger.Information("{{{propertyName}}}", 1);
                           }
                       }
                       """;

        var outcome = await AnalyzerTestHost.AnalyzeAsync(
            source,
            editorConfig: /*lang=editorconfig*/ """
                                                dotnet_code_quality.AASL.ignored_properties_regex = ^a
                                                dotnet_code_quality.AASL0009.ignored_properties_regex = (a+)+$
                                                """,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.Contains(outcome.Diagnostics, d => d.Id == "AASL0009");
    }

    [Fact]
    public Task Timed_out_ignored_regex_is_disabled_for_later_property_names()
    {
        // The pattern ignores `aaa`, unless matching the expensive name before it has timed out.
        var expensive = new string('a', 5_000) + "b";
        return AnalyzerTestHost.VerifyAsync(
            $$"""
              using Serilog;
              class C
              {
                  void M() => Log.Information("{|AASL0009:{{{expensive}}}|} {|AASL0009:{aaa}|}", 1, 2);
              }
              """,
            editorConfig: "dotnet_code_quality.AASL.ignored_properties_regex = (a+)+$");
    }

    [Fact]
    public Task Ignored_regex_does_not_run_for_compliant_context_property_names()
    {
        // The pattern ignores `aaa`, unless matching the expensive name before it has timed out.
        var expensive = "A" + new string('a', 5_000) + "b";
        return AnalyzerTestHost.VerifyAsync(
            $$"""
              using Serilog;
              using Serilog.Context;
              class C
              {
                  void M()
                  {
                      LogContext.PushProperty("{{expensive}}", 1);
                      Log.ForContext("{{expensive}}", 1);
                      LogContext.PushProperty("aaa", 1);
                      Log.ForContext("aaa", 1);
                      LogContext.PushProperty({|AASL0010:"bbb"|}, 1);
                  }
              }
              """,
            editorConfig: "dotnet_code_quality.AASL.ignored_properties_regex = (a+)+$");
    }

    [Theory]
    [InlineData("AASL")]
    [InlineData("AASL0010")]
    public Task Ignored_regex_applies_to_context_property_names(string scope)
    {
        return AnalyzerTestHost.VerifyAsync(
            /*lang=csharp*/ """
                            using Serilog;
                            using Serilog.Context;
                            class C
                            {
                                void M()
                                {
                                    LogContext.PushProperty("legacy_id", 1);
                                    Log.ForContext("legacy_id", 1);
                                    LogContext.PushProperty({|AASL0010:"user_id"|}, 1);
                                    Log.ForContext({|AASL0010:"user_id"|}, 1);
                                    LogContext.PushProperty("UserId", 1);
                                    LogContext.PushProperty("SourceContext", 1);
                                    LogContext.PushProperty("source_context", 1);
                                    LogContext.PushProperty("", 1);
                                }
                            }
                            """,
            editorConfig: $"dotnet_code_quality.{scope}.ignored_properties_regex = ^legacy");
    }

    [Fact]
    public Task Camel_case_context_property()
    {
        return AnalyzerTestHost.VerifyAsync(
            /*lang=csharp*/ """
                            using Serilog.Context;
                            public static class Program
                            {
                                public static void Main()
                                {
                                    LogContext.PushProperty({|AASL0010:"Test"|}, 1);
                                }
                            }
                            """,
            editorConfig: "dotnet_code_quality.AASL0010.property_naming = camel_case");
    }

    [Fact]
    public Task Conflicting_rule_scoped_naming_is_isolated()
    {
        return AnalyzerTestHost.VerifyAsync(
            /*lang=csharp*/ """
                            using Serilog;
                            using Serilog.Context;
                            public static class Program
                            {
                                public static void Main()
                                {
                                    Log.Logger.Information("{myProperty}", 1);
                                    LogContext.PushProperty({|AASL0010:"myProperty"|}, 1);
                                }
                            }
                            """,
            editorConfig: /*lang=editorconfig*/ """
                                                dotnet_code_quality.AASL0009.property_naming = camel_case
                                                dotnet_code_quality.AASL0010.property_naming = snake_case
                                                """);
    }

    [Fact]
    public Task Context_property_naming()
    {
        return AnalyzerTestHost.VerifyAsync( /*lang=csharp*/ """
                                                             using Serilog.Context;
                                                             public static class Program
                                                             {
                                                                 public static void Main()
                                                                 {
                                                                     LogContext.PushProperty({|AASL0010:"test"|}, 1);
                                                                 }
                                                             }
                                                             """);
    }

    [Fact]
    public Task SemanticConventions_context_names_are_valid()
    {
        return AnalyzerTestHost.VerifyAsync(
            /*lang=csharp*/ """
                            using Serilog.Context;
                            public static class Program
                            {
                                public static void Main()
                                {
                                    LogContext.PushProperty("service.name", "api");
                                    LogContext.PushProperty("http.request.method", "GET");
                                    LogContext.PushProperty("http.response.status_code", 200);
                                    LogContext.PushProperty("exception.type", "IOException");
                                    LogContext.PushProperty("db.system.name", "postgresql");
                                }
                            }
                            """,
            editorConfig: "dotnet_code_quality.AASL.property_naming = semantic_conventions");
    }

    [Fact]
    public Task SemanticConventions_template_names_are_valid()
    {
        return AnalyzerTestHost.VerifyAsync(
            /*lang=csharp*/ """
                            using Serilog;
                            public static class Program
                            {
                                public static void Main()
                                {
                                    Log.Logger.Information("Call {http.request.method} {url.scheme}", "GET", "https");
                                    Log.Logger.Information("Status {http.response.status_code}", 200);
                                }
                            }
                            """,
            editorConfig: "dotnet_code_quality.AASL.property_naming = semantic_conventions");
    }

    [Fact]
    public Task SemanticConventions_does_not_warn_on_mel_log_extensions()
    {
        return AnalyzerTestHost.VerifyAsync(
            /*lang=csharp*/ """
                            using Microsoft.Extensions.Logging;
                            public static class Program
                            {
                                public static void Main(ILogger logger)
                                {
                                    logger.LogInformation("Call {http.request.method}", "GET");
                                }
                            }
                            """,
            editorConfig: "dotnet_code_quality.AASL.property_naming = semantic_conventions");
    }

    [Fact]
    public Task SemanticConventions_alias_semconv()
    {
        return AnalyzerTestHost.VerifyAsync(
            /*lang=csharp*/ """
                            using Serilog.Context;
                            public static class Program
                            {
                                public static void Main()
                                {
                                    LogContext.PushProperty("service.name", "api");
                                }
                            }
                            """,
            editorConfig: "dotnet_code_quality.AASL.property_naming = semconv");
    }

    [Fact]
    public Task SemanticConventions_pascal_context_property()
    {
        return AnalyzerTestHost.VerifyAsync(
            /*lang=csharp*/ """
                            using Serilog.Context;
                            public static class Program
                            {
                                public static void Main()
                                {
                                    LogContext.PushProperty({|AASL0010:"OrderId"|}, 1);
                                }
                            }
                            """,
            editorConfig: "dotnet_code_quality.AASL.property_naming = semantic_conventions");
    }

    [Fact]
    public Task SemanticConventions_pascal_template_property()
    {
        return AnalyzerTestHost.VerifyAsync(
            /*lang=csharp*/ """
                            using Serilog;
                            public static class Program
                            {
                                public static void Main()
                                {
                                    Log.Logger.Information("{|AASL0009:{OrderId}|}", 1);
                                }
                            }
                            """,
            editorConfig: "dotnet_code_quality.AASL.property_naming = semantic_conventions");
    }

    [Fact]
    public Task SemanticConventions_scoped_to_context_rule()
    {
        return AnalyzerTestHost.VerifyAsync(
            /*lang=csharp*/ """
                            using Serilog;
                            using Serilog.Context;
                            public static class Program
                            {
                                public static void Main()
                                {
                                    Log.Logger.Information("{OrderId}", 1);
                                    LogContext.PushProperty("service.name", "api");
                                    LogContext.PushProperty({|AASL0010:"OrderId"|}, 1);
                                }
                            }
                            """,
            editorConfig: "dotnet_code_quality.AASL0010.property_naming = semantic_conventions");
    }

    [Fact]
    public Task Generated_logging_uses_rule_scoped_template_naming_over_prefix()
    {
        return AnalyzerTestHost.VerifyAsync(
            /*lang=csharp*/ """
                            using Microsoft.Extensions.Logging;
                            public static partial class Log
                            {
                                [{|AASL0012:LoggerMessage|}(EventId = 1, Level = LogLevel.Information, Message = "Started {service.name}")]
                                public static partial void Started(ILogger logger, string service);
                            }
                            """,
            editorConfig: /*lang=editorconfig*/ """
                                                dotnet_code_quality.AASL.property_naming = camel_case
                                                dotnet_code_quality.AASL0009.property_naming = semantic_conventions
                                                """);
    }

    [Fact]
    public Task Elastic_naming_rewrites_underscore_components()
    {
        return AnalyzerTestHost.VerifyAsync(
            /*lang=csharp*/ """
                            using Serilog;
                            public static class Program
                            {
                                public static void Main()
                                {
                                    Log.Logger.Information("{|AASL0009:{http.response.status_code}|}", 200);
                                }
                            }
                            """,
            editorConfig: "dotnet_code_quality.AASL.property_naming = elastic_naming");
    }

    [Fact]
    public Task SemanticConventions_non_ascii_is_rewritten()
    {
        return AnalyzerTestHost.VerifyAsync(
            /*lang=csharp*/ """
                            using Serilog;
                            public static class Program
                            {
                                public static void Main()
                                {
                                    Log.Logger.Information("{|AASL0009:{MyCafé}|}", 1);
                                }
                            }
                            """,
            editorConfig: "dotnet_code_quality.AASL.property_naming = semantic_conventions");
    }

    [Fact]
    public Task SemanticConventions_leading_digit_is_not_flagged()
    {
        return AnalyzerTestHost.VerifyAsync(
            /*lang=csharp*/ """
                            using Serilog;
                            public static class Program
                            {
                                public static void Main()
                                {
                                    Log.Logger.Information("{1name}", 1);
                                }
                            }
                            """,
            editorConfig: "dotnet_code_quality.AASL.property_naming = semantic_conventions");
    }

    [Fact]
    public Task Context_interpolated_name_is_ignored()
    {
        return AnalyzerTestHost.VerifyAsync( /*lang=csharp*/ """
                                                             using Serilog.Context;
                                                             public static class Program
                                                             {
                                                                 public static void Main()
                                                                 {
                                                                     var x = "t";
                                                                     LogContext.PushProperty($"{x}est", 1);
                                                                 }
                                                             }
                                                             """);
    }
}
