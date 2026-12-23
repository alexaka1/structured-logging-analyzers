using Alexaka1.Analyzers.StructuredLogging.CodeFixes;
using Alexaka1.Analyzers.StructuredLogging.Tests.Infrastructure;

using Xunit;

namespace Alexaka1.Analyzers.StructuredLogging.Tests.Fixes;

public sealed class ContextualLoggerTypeFixTests
{
    [Fact]
    public Task AASL0004_replaces_constructor_logger_category()
    {
        return AnalyzerTestHost.VerifyFixAsync(
            /*lang=csharp*/ """
                            using Microsoft.Extensions.Logging;
                            class A
                            {
                                public A({|AASL0004:ILogger<B>|} log) { }
                            }
                            class B { }
                            """,
            /*lang=csharp*/ """
                            using Microsoft.Extensions.Logging;
                            class A
                            {
                                public A(ILogger<A> log) { }
                            }
                            class B { }
                            """,
            "AASL0004",
            typeof(ReplaceContextualLoggerTypeCodeFixProvider));
    }

    [Fact]
    public Task AASL0004_updates_matching_field()
    {
        return AnalyzerTestHost.VerifyFixAsync(
            /*lang=csharp*/ """
                            using Microsoft.Extensions.Logging;
                            class A
                            {
                                ILogger<B> _log;
                                public A({|AASL0004:ILogger<B>|} log)
                                {
                                    _log = log;
                                }
                            }
                            class B { }
                            """,
            /*lang=csharp*/ """
                            using Microsoft.Extensions.Logging;
                            class A
                            {
                                ILogger<A> _log;
                                public A(ILogger<A> log)
                                {
                                    _log = log;
                                }
                            }
                            class B { }
                            """,
            "AASL0004",
            typeof(ReplaceContextualLoggerTypeCodeFixProvider));
    }

    [Fact]
    public Task AASL0004_primary_constructor()
    {
        return AnalyzerTestHost.VerifyFixAsync(
            /*lang=csharp*/ """
                            using Microsoft.Extensions.Logging;
                            class A({|AASL0004:ILogger<B>|} log)
                            {
                                private readonly ILogger<B> _log = log;
                            }
                            class B { }
                            """,
            /*lang=csharp*/ """
                            using Microsoft.Extensions.Logging;
                            class A(ILogger<A> log)
                            {
                                private readonly ILogger<A> _log = log;
                            }
                            class B { }
                            """,
            "AASL0004",
            typeof(ReplaceContextualLoggerTypeCodeFixProvider));
    }

    [Fact]
    public Task AASL0004_uses_containing_type_across_namespaces()
    {
        return AnalyzerTestHost.VerifyFixAsync(
            /*lang=csharp*/ """
                            using Microsoft.Extensions.Logging;
                            namespace X { class A { } }
                            namespace Y
                            {
                                class A
                                {
                                    public A({|AASL0004:ILogger<X.A>|} log) { }
                                }
                            }
                            """,
            /*lang=csharp*/ """
                            using Microsoft.Extensions.Logging;
                            namespace X { class A { } }
                            namespace Y
                            {
                                class A
                                {
                                    public A(ILogger<A> log) { }
                                }
                            }
                            """,
            "AASL0004",
            typeof(ReplaceContextualLoggerTypeCodeFixProvider));
    }

    [Fact]
    public Task AASL0004_replaces_ForContext_type_argument()
    {
        return AnalyzerTestHost.VerifyFixAsync(
            /*lang=csharp*/ """
                            using Serilog;
                            class A
                            {
                                void M(ILogger log)
                                {
                                    {|AASL0004:log.ForContext<B>()|};
                                }
                            }
                            class B { }
                            """,
            /*lang=csharp*/ """
                            using Serilog;
                            class A
                            {
                                void M(ILogger log)
                                {
                                    log.ForContext<A>();
                                }
                            }
                            class B { }
                            """,
            "AASL0004",
            typeof(ReplaceContextualLoggerTypeCodeFixProvider));
    }

    [Fact]
    public Task AASL0004_replaces_concrete_logger_ForContext_type_argument()
    {
        return AnalyzerTestHost.VerifyFixAsync(
            /*lang=csharp*/ """
                            using Serilog;
                            using Serilog.Core;
                            public class Other { }
                            public class Orders
                            {
                                private static readonly Logger Root = new LoggerConfiguration().CreateLogger();
                                private static readonly ILogger Log = {|AASL0004:Root.ForContext<Other>()|};
                            }
                            """,
            /*lang=csharp*/ """
                            using Serilog;
                            using Serilog.Core;
                            public class Other { }
                            public class Orders
                            {
                                private static readonly Logger Root = new LoggerConfiguration().CreateLogger();
                                private static readonly ILogger Log = Root.ForContext<Orders>();
                            }
                            """,
            "AASL0004",
            typeof(ReplaceContextualLoggerTypeCodeFixProvider));
    }

    [Fact]
    public Task AASL0004_does_not_rewrite_nested_type()
    {
        return AnalyzerTestHost.VerifyFixAsync(
            /*lang=csharp*/ """
                            using Microsoft.Extensions.Logging;
                            class A
                            {
                                public A({|AASL0004:ILogger<B>|} log) { }
                                class Nested
                                {
                                    public Nested(ILogger<B> log) { }
                                }
                            }
                            class B { }
                            """,
            /*lang=csharp*/ """
                            using Microsoft.Extensions.Logging;
                            class A
                            {
                                public A(ILogger<A> log) { }
                                class Nested
                                {
                                    public Nested(ILogger<B> log) { }
                                }
                            }
                            class B { }
                            """,
            "AASL0004",
            typeof(ReplaceContextualLoggerTypeCodeFixProvider),
            remainingCount: 1);
    }

    [Theory]
    [InlineData("Microsoft.Extensions.Logging.ILogger<{0}>")]
    [InlineData("global::Microsoft.Extensions.Logging.ILogger<{0}>")]
    [InlineData("Microsoft.Extensions.Logging.ILogger<{0}>?")]
    [InlineData("Logging::ILogger<{0}>")]
    [InlineData("ILogger< /* category */ {0} >")]
    public Task Every_spelling_of_the_logger_type_is_fixed(string type)
    {
        static string Source(string field, string parameter) =>
            $$"""
              #nullable enable
              using Microsoft.Extensions.Logging;
              using Logging = Microsoft.Extensions.Logging;
              class Other { }
              class A
              {
                  {{field}} _log;
                  public A({{parameter}} log) => _log = log;
              }
              """;

        var wrong = type.Replace("{0}", "Other", StringComparison.Ordinal);
        var right = type.Replace("{0}", "A", StringComparison.Ordinal);
        return AnalyzerTestHost.VerifyFixAsync(
            Source(wrong, "{|AASL0004:" + wrong + "|}"),
            Source(right, right),
            "AASL0004",
            typeof(ReplaceContextualLoggerTypeCodeFixProvider));
    }

    [Theory]
    [InlineData("static void Use(object o) { } void M() => Use({0});", "Log.ForContext<Other>()",
        "Log.ForContext<A>()")]
    [InlineData("string[] _names = []; public A({0} log) { }", "ILogger<Other>", "ILogger<A>")]
    public Task Category_is_fixed_next_to_unrelated_code(string members, string wrong, string right)
    {
        var source = $"using Microsoft.Extensions.Logging; using Serilog; class Other {{ }} class A {{ {members} }}";
        return AnalyzerTestHost.VerifyFixAsync(
            source.Replace("{0}", "{|AASL0004:" + wrong + "|}", StringComparison.Ordinal),
            source.Replace("{0}", right, StringComparison.Ordinal),
            "AASL0004",
            typeof(ReplaceContextualLoggerTypeCodeFixProvider));
    }

    [Fact]
    public Task Statically_imported_ForContext_is_fixed()
    {
        const string source = """
                              using static Serilog.Log;
                              class Other { }
                              class A { Serilog.ILogger _log = 0; }
                              """;
        return AnalyzerTestHost.VerifyFixAsync(
            source.Replace("0", "{|AASL0004:ForContext<Other>()|}", StringComparison.Ordinal),
            source.Replace("0", "ForContext<A>()", StringComparison.Ordinal),
            "AASL0004",
            typeof(ReplaceContextualLoggerTypeCodeFixProvider));
    }
}
