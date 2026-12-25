using Alexaka1.Analyzers.StructuredLogging.CodeFixes;
using Alexaka1.Analyzers.StructuredLogging.Tests.Infrastructure;

using Microsoft.CodeAnalysis.CodeFixes;

using Xunit;

namespace Alexaka1.Analyzers.StructuredLogging.Tests.Fixes;

/// <summary>Fix All binds the calls of a file together, but each must get the same answer as on its own.</summary>
public sealed class FixAllInteractionTests
{
    [Theory]
    // The second call removes an error, which must not hide the one that the first call would add.
    [InlineData(
        """
        Audit.AddsError("{Error}", ex);
        Audit.RemovesError("{Error}", ex);
        """,
        """
        Audit.AddsError("{Error}", ex);
        Audit.RemovesError(ex, "");
        """)]
    // The call that would add an error must not keep the others from their fix.
    [InlineData(
        """
        logger.LogError("First {Error}", ex);
        Audit.AddsError("{Error}", ex);
        logger.LogError("Last", ex);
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
    // Only one exception of a call can move.
    [InlineData(
        """
        logger.LogError("{First} {Second}", ex, ex);
        """,
        """
        logger.LogError(ex, "{Second}", ex);
        """)]
    // A call in an argument that keeps its place.
    [InlineData(
        """
        logger.LogError("{Action} {Error}", (Action)(() => logger.LogError("Inner {Error}", ex)), ex);
        """,
        """
        logger.LogError(ex, "{Action}", (Action)(() => logger.LogError(ex, "Inner")));
        """)]
    // The batch fixer removed the last exception of the inner call and did not fix the outer one.
    [InlineData(
        """
        logger.LogError("Outer", (Action)(() => { logger.LogError("{Error}", ex, ex); }), ex);
        """,
        """
        logger.LogError(ex, "Outer", (Action)(() => { logger.LogError(ex, "", ex); }));
        """)]
    // A call in the exception that moves.
    [InlineData(
        """
        logger.LogError("{Error}", Audit.Run(() => logger.LogError("Inner {Error}", ex)));
        """,
        """
        logger.LogError(Audit.Run(() => logger.LogError("Inner {Error}", ex)), "");
        """)]
    // Half-written code.
    [InlineData(
        """
        logger.LogError("A {Error}", ex);
        Missing(;
        logger?.LogError("B {Error}", ex);
        """,
        """
        logger.LogError(ex, "A");
        Missing(;
        logger?.LogError(ex, "B");
        """)]
    public Task Moves_exceptions(string statements, string expected) =>
        VerifyAsync(statements, expected, typeof(MoveExceptionArgumentCodeFixProvider),
            "MoveExceptionArgumentCodeFixProvider");

    [Theory]
    // A call in the template of another one.
    [InlineData(
        """
        logger.LogError($"{Audit.Run(() => logger.LogError($"Inner {name}"))}");
        logger.LogError($"After {name}");
        """,
        """
        logger.LogError("{Run}", Audit.Run(() => logger.LogError($"Inner {name}")));
        logger.LogError("After {Name}", name);
        """)]
    // A call in a value of another one.
    [InlineData(
        """
        logger.LogError($"Outer {name}", (Action)(() => logger.LogError($"Inner {name}")));
        """,
        """
        logger.LogError("Outer {Name}", name, (Action)(() => logger.LogError("Inner {Name}", name)));
        """)]
    public Task Converts_interpolations(string statements, string expected) =>
        VerifyAsync(statements, expected, typeof(ConvertInterpolatedTemplateCodeFixProvider),
            "ConvertInterpolatedTemplateCodeFixProvider.Leaf");

    [Theory]
    [InlineData(typeof(MoveExceptionArgumentCodeFixProvider))]
    [InlineData(typeof(ConvertInterpolatedTemplateCodeFixProvider))]
    public void Supports_the_scopes_of_the_batch_fixer(Type codeFixType) =>
        Assert.Equal(
            WellKnownFixAllProviders.BatchFixer.GetSupportedFixAllScopes(),
            ((CodeFixProvider)Activator.CreateInstance(codeFixType)!).GetFixAllProvider()!.GetSupportedFixAllScopes());

    private static async Task VerifyAsync(string statements, string expected, Type codeFixType, string equivalenceKey)
    {
        Assert.Equal(Wrap(expected), await AnalyzerTestHost.FixAllAsync(Wrap(statements), codeFixType, equivalenceKey));

        static string Wrap(string statements) =>
            $$"""
              using System;
              using Microsoft.Extensions.Logging;
              using NLog;
              class C
              {
                  void M(Microsoft.Extensions.Logging.ILogger logger, Exception ex, string name)
                  {
              {{statements}}
                  }
              }
              static class Audit
              {
                  [MessageTemplateFormatMethod("template")]
                  public static void AddsError(string template, params object[] values) { }
                  [Obsolete("", true), MessageTemplateFormatMethod("template")]
                  public static void AddsError(Exception ex, string template, params object[] values) { }
                  [Obsolete("", true), MessageTemplateFormatMethod("template")]
                  public static void RemovesError(string template, params object[] values) { }
                  [MessageTemplateFormatMethod("template")]
                  public static void RemovesError(Exception ex, string template, params object[] values) { }
                  [MessageTemplateFormatMethod("template")]
                  public static string[] ChangesType(string template, params object[] values) => [];
                  [MessageTemplateFormatMethod("template")]
                  public static string ChangesType(Exception ex, string template, params object[] values) => "";
                  public static Exception Run(Action action) => new();
              }
              """;
    }
}
