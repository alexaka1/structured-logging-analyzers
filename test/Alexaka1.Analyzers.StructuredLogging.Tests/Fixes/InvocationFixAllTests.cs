using Alexaka1.Analyzers.StructuredLogging.CodeFixes;
using Alexaka1.Analyzers.StructuredLogging.Tests.Infrastructure;

using Microsoft.CodeAnalysis.CodeFixes;

using Xunit;

namespace Alexaka1.Analyzers.StructuredLogging.Tests.Fixes;

/// <summary>Fix All rewrites all calls of a file together, but each must be judged as if it were alone.</summary>
public sealed class InvocationFixAllTests
{
    private const string Audit = """
                                 public static class Audit
                                 {
                                     [NLog.MessageTemplateFormatMethod("template")]
                                     public static void AddsError(string template, params object[] values) { }
                                     [System.Obsolete("", true)]
                                     [NLog.MessageTemplateFormatMethod("template")]
                                     public static void AddsError(System.Exception ex, string template, params object[] values) { }

                                     [System.Obsolete("", true)]
                                     [NLog.MessageTemplateFormatMethod("template")]
                                     public static void RemovesError(string template, params object[] values) { }
                                     [NLog.MessageTemplateFormatMethod("template")]
                                     public static void RemovesError(System.Exception ex, string template, params object[] values) { }

                                     [NLog.MessageTemplateFormatMethod("template")]
                                     public static string[] ChangesType(string template, params object[] values) => [];
                                     [NLog.MessageTemplateFormatMethod("template")]
                                     public static string ChangesType(System.Exception ex, string template, params object[] values) => "";

                                     public static System.Exception Run(System.Action action) => new();
                                 }
                                 """;

    [Theory]
    // The error that the first call would add must not be hidden by the error that the second one removes.
    [InlineData(
        """
        Audit.AddsError("{Error}", ex);
        Audit.RemovesError("{Error}", ex);
        """,
        """
        Audit.AddsError("{Error}", ex);
        Audit.RemovesError(ex, "");
        """)]
    // The error of the rejected call must not reject the others.
    [InlineData(
        """
        logger.LogError("First {Error}", ex);
        Audit.AddsError("{Error}", ex);
        logger.LogError("Last {Error}", ex);
        """,
        """
        logger.LogError(ex, "First");
        Audit.AddsError("{Error}", ex);
        logger.LogError(ex, "Last");
        """)]
    // `names` stays an array, which would become all values of the second call.
    [InlineData(
        """
        var names = Audit.ChangesType("{Error}", ex);
        logger.LogError("{Error} {Names}", ex, names);
        """,
        """
        var names = Audit.ChangesType("{Error}", ex);
        logger.LogError("{Error} {Names}", ex, names);
        """)]
    // A call inside an argument that stays where it is.
    [InlineData(
        """
        logger.LogError("{Action} {Error}", (Action)(() => logger.LogError("Inner {Error}", ex)), ex);
        """,
        """
        logger.LogError(ex, "{Action}", (Action)(() => logger.LogError(ex, "Inner")));
        """)]
    // The outer call moves the text of the inner one, which keeps its diagnostic.
    [InlineData(
        """
        logger.LogError("{Error}", Audit.Run(() => logger.LogError("Inner {Error}", ex)));
        """,
        """
        logger.LogError(Audit.Run(() => logger.LogError("Inner {Error}", ex)), "");
        """)]
    [InlineData(
        """
        logger?.LogError("A {Id} {Error}", 1, ex); logger?.LogError("B {Error}", ex);
        logger.LogError("C {Id} {Error}", // the id
            1,
            /* the exception */ ex);
        logger.LogError("D {Error}",
        #if !DEBUG
            ex);
        #endif
        #if DEBUG
        logger.LogError("Disabled {Error}", ex);
        #else
        logger.LogError("E {Error}", ex);
        #endif
        """,
        """
        logger?.LogError(ex, "A {Id}", 1); logger?.LogError(ex, "B");
        logger.LogError(/* the exception */ ex, "C {Id}", // the id
            1);
        logger.LogError("D {Error}",
        #if !DEBUG
            ex);
        #endif
        #if DEBUG
        logger.LogError("Disabled {Error}", ex);
        #else
        logger.LogError(ex, "E");
        #endif
        """)]
    // Half-written code. The analyzer still reports calls that do not bind, but they have no fix.
    [InlineData(
        """
        logger.LogError("A {Error}", ex);
        Missing(;
        var x = logger.
        logger.LogError("B {Error}", ex);
        logger.LogError("C {Error} {Id}", ex, unknown);
        """,
        """
        logger.LogError(ex, "A");
        Missing(;
        var x = logger.
        logger.LogError("B {Error}", ex);
        logger.LogError("C {Error} {Id}", ex, unknown);
        """)]
    public Task Moves_exceptions(string statements, string expected) =>
        VerifyAsync(statements, expected, typeof(MoveExceptionArgumentCodeFixProvider),
            nameof(MoveExceptionArgumentCodeFixProvider));

    [Theory]
    [InlineData(
        """
        logger.LogError($"{Audit.Run(() => logger.LogError($"Inner {name}"))}");
        logger.LogError($"After {name}");
        """,
        """
        logger.LogError("{Run}", Audit.Run(() => logger.LogError($"Inner {name}")));
        logger.LogError("After {Name}", name);
        """)]
    [InlineData(
        """
        logger.LogError($"Outer {name}", (Action)(() => logger.LogError($"Inner {name}")));
        """,
        """
        logger.LogError("Outer {Name}", name, (Action)(() => logger.LogError("Inner {Name}", name)));
        """)]
    // `{{` is an error in this raw string, and the rewritten inner call then breaks the parse of the next method.
    [InlineData(
        """"
        Console.WriteLine($"""{{b}}{Audit.Run(() => logger.LogError($" {name} z"))}""");
        }
        void Next(ILogger logger, string name)
        {
        logger.LogError($"After {name}");
        """",
        """"
        Console.WriteLine($"""{{b}}{Audit.Run(() => logger.LogError($" {name} z"))}""");
        }
        void Next(ILogger logger, string name)
        {
        logger.LogError("After {Name}", name);
        """")]
    public Task Converts_interpolations(string statements, string expected) =>
        VerifyAsync(statements, expected, typeof(ConvertInterpolatedTemplateCodeFixProvider),
            "ConvertInterpolatedTemplateCodeFixProvider.Leaf");

    // A call whose qualified name equals its leaf name does not offer the qualified action.
    [Theory]
    [InlineData("ConvertInterpolatedTemplateCodeFixProvider.Leaf",
        """
        logger.LogError("{HResult}", ex.HResult);
        logger.LogError("{Name}", name);
        """)]
    [InlineData("ConvertInterpolatedTemplateCodeFixProvider.Qualified",
        """
        logger.LogError("{ExHResult}", ex.HResult);
        logger.LogError($"{name}");
        """)]
    public Task Applies_only_the_chosen_action(string equivalenceKey, string expected) =>
        VerifyAsync(
            """
            logger.LogError($"{ex.HResult}");
            logger.LogError($"{name}");
            """,
            expected,
            typeof(ConvertInterpolatedTemplateCodeFixProvider),
            equivalenceKey);

    [Theory]
    [InlineData(FixAllScope.ContainingMember, 1)]
    [InlineData(FixAllScope.ContainingType, 2)]
    [InlineData(FixAllScope.Document, 3)]
    [InlineData(FixAllScope.Project, 6)]
    [InlineData(FixAllScope.Solution, 12)]
    public async Task Fixes_the_chosen_scope(FixAllScope scope, int expectedCount)
    {
        const string body = """
                            {
                                void First(ILogger logger, Exception ex) => logger.LogError("{Error}", ex);
                                void Second(ILogger logger, Exception ex) => logger.LogError("{Error}", ex);
                            }
                            """;
        const string usings = "using System;\nusing Microsoft.Extensions.Logging;\n";
        const string other = " { void M(ILogger logger, Exception ex) => logger.LogError(\"{Error}\", ex); }";

        var updated = await AnalyzerTestHost.FixAllAsync(
            [usings + "class A " + body + "class B" + other, usings + "class C " + body + "class D" + other],
            typeof(MoveExceptionArgumentCodeFixProvider),
            nameof(MoveExceptionArgumentCodeFixProvider),
            scope,
            projectCount: 2,
            containing: scope is FixAllScope.ContainingMember or FixAllScope.ContainingType ? "\"{Error}\"" : null);

        Assert.Equal(expectedCount, updated.Sum(text => text.Split("LogError(ex, \"\")").Length - 1));
        Assert.Equal(12 - expectedCount, updated.Sum(text => text.Split("LogError(\"{Error}\", ex)").Length - 1));
    }

    [Fact]
    public async Task Keeps_carriage_returns()
    {
        var updated = await RunAsync(
            """
                logger.LogError(
                    // the template
                    "No hole",
                    ex);
                logger.LogError(
                    "{Error}",
                    ex);
                """.ReplaceLineEndings("\r\n"),
            typeof(MoveExceptionArgumentCodeFixProvider),
            nameof(MoveExceptionArgumentCodeFixProvider));

        Assert.Equal(
            Wrap("""
                 logger.LogError(
                     ex,
                     // the template
                     "No hole");
                 logger.LogError(
                     ex,
                     "");
                 """).ReplaceLineEndings("\r\n"),
            updated);
    }

    [Fact]
    public async Task Stops_when_cancelled()
    {
        using var cancellation = new CancellationTokenSource();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => AnalyzerTestHost.FixAllAsync(
            [Wrap("logger.LogError(\"{Error}\", ex);"), Audit],
            typeof(MoveExceptionArgumentCodeFixProvider),
            nameof(MoveExceptionArgumentCodeFixProvider),
            cancelAfterDiagnostics: cancellation));
    }

    private static async Task
        VerifyAsync(string statements, string expected, Type codeFixType, string equivalenceKey) =>
        Assert.Equal(
            Wrap(expected),
            await RunAsync(statements, codeFixType, equivalenceKey),
            ignoreLineEndingDifferences: true);

    private static async Task<string> RunAsync(string statements, Type codeFixType, string equivalenceKey)
    {
        var source = Wrap(statements);
        if (statements.Contains('\r'))
        {
            source = source.ReplaceLineEndings("\r\n");
        }

        return (await AnalyzerTestHost.FixAllAsync([source, Audit], codeFixType, equivalenceKey))[0];
    }

    private static string Wrap(string statements) => $$"""
                                                       using System;
                                                       using Microsoft.Extensions.Logging;
                                                       class C
                                                       {
                                                           void M(ILogger logger, Exception ex, string name)
                                                           {
                                                       {{statements}}
                                                           }
                                                       }
                                                       """;
}
