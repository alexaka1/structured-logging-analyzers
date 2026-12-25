using System.Collections.Immutable;
using System.Text;

using Alexaka1.Analyzers.StructuredLogging.CodeFixes;
using Alexaka1.Analyzers.StructuredLogging.Tests.Infrastructure;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.Text;

using Xunit;

namespace Alexaka1.Analyzers.StructuredLogging.Tests.Fixes;

/// <summary>Fix All changes a file once, but must give the text that <c>BatchFixer</c> gives.</summary>
public sealed class FileFixAllProviderTests
{
    private const string Statements =
        """
        logger.LogInformation("Got {orderId} for {userName}.", id, name);
        nlog.Info("Pos {0} and {1}.", id, name);
        Log.Information("A {order}.", new { Id = id }); Log.Information(@"B {order} "" {Other}.", order, new { Id = id });
        Log.Information("Split {order" + "Id} {userName}" + " end.", id, name);
        Log.Information("{0} of {1}", order.Id, order.Child.Id);
        LogContext.PushProperty(@"orderId", order /* why */);
        Log.ForContext("chainA", order).ForContext("chainB", order).Information("Done.");
        LogContext.PushProperty("lines",
            order
        );
        LogContext.PushProperty("broken", order;
        Log.Information("Unfinished {orderId}.", id
        """;

    [Theory]
    [InlineData(typeof(RenameTemplatePropertyCodeFixProvider), "RenameTemplatePropertyCodeFixProvider.Leaf")]
    [InlineData(typeof(RenameTemplatePropertyCodeFixProvider), "RenameTemplatePropertyCodeFixProvider.Qualified")]
    [InlineData(typeof(RemoveTrailingPeriodCodeFixProvider), nameof(RemoveTrailingPeriodCodeFixProvider))]
    [InlineData(typeof(AddDestructuringCodeFixProvider), nameof(AddDestructuringCodeFixProvider))]
    [InlineData(typeof(RenameContextPropertyCodeFixProvider), nameof(RenameContextPropertyCodeFixProvider))]
    [InlineData(typeof(AddContextDestructuringCodeFixProvider), nameof(AddContextDestructuringCodeFixProvider))]
    public Task Matches_the_batch_fixer(Type codeFixType, string equivalenceKey) =>
        VerifyBatchFixerResultAsync(Statements, codeFixType, equivalenceKey);

    // Roslyn sees overlapping edits in the first call, so BatchFixer fixes only its outer part.
    [Theory]
    [InlineData("""LogContext.PushProperty("outer", Wrap(LogContext.PushProperty("inner", order)));""")]
    [InlineData("""LogContext.PushProperty("outer", Wrap(LogContext.PushProperty("inner", order /* why */) ));""")]
    public Task Matches_the_batch_fixer_for_nested_context_calls(string statement) =>
        VerifyBatchFixerResultAsync(
            statement, typeof(AddContextDestructuringCodeFixProvider), nameof(AddContextDestructuringCodeFixProvider));

    private static async Task VerifyBatchFixerResultAsync(string statements, Type codeFixType, string equivalenceKey)
    {
        var source = SourceText.From(Wrap(statements).ReplaceLineEndings("\r\n"), Encoding.Unicode);

        var expected = await AnalyzerTestHost.RunFixAllAsync(
            source, codeFixType, equivalenceKey, useBatchFixer: true);
        var actual = await AnalyzerTestHost.RunFixAllAsync(source, codeFixType, equivalenceKey);

        Assert.NotNull(expected);
        Assert.NotNull(actual);
        Assert.NotEqual(source.ToString(), expected.ToString());
        Assert.Equal(expected.ToString(), actual.ToString());
        Assert.Equal(expected.Encoding, actual.Encoding);
        Assert.Equal(WellKnownFixAllProviders.BatchFixer.GetSupportedFixAllScopes(),
            ((CodeFixProvider)Activator.CreateInstance(codeFixType)!).GetFixAllProvider()!.GetSupportedFixAllScopes());
    }

    [Theory]
    [InlineData(typeof(RenameTemplatePropertyCodeFixProvider))]
    [InlineData(typeof(AddContextDestructuringCodeFixProvider))]
    public async Task Offers_nothing_when_nothing_is_fixable(Type codeFixType) =>
        Assert.Null(await AnalyzerTestHost.RunFixAllAsync(
            SourceText.From(Wrap(Statements)), codeFixType, equivalenceKey: null));

    [Fact]
    public async Task Adds_context_destructuring_with_the_format_settings_of_the_user()
    {
        var updated = await AnalyzerTestHost.RunFixAllAsync(
            SourceText.From(Wrap("""LogContext.PushProperty("A",order);""")),
            typeof(AddContextDestructuringCodeFixProvider),
            nameof(AddContextDestructuringCodeFixProvider),
            "csharp_space_after_comma = false");

        Assert.Equal(
            Wrap("""LogContext.PushProperty("A",order,destructureObjects: true);"""),
            updated?.ToString());
    }

    // The analyzer never reports a second fix for a hole of an NLog template, so the test adds one.
    [Theory]
    [InlineData(true, """nlog.Info("{Other} {1}", id, name);""")]
    [InlineData(false, """nlog.Info("{Id} {Name}", id, name);""")]
    public async Task Applies_the_first_of_two_conflicting_fixes_and_no_part_of_the_other(
        bool conflictFirst, string expected)
    {
        var updated = await AnalyzerTestHost.RunFixAllAsync(
            SourceText.From(Wrap("""nlog.Info("{0} {1}", id, name);""")),
            typeof(RenameTemplatePropertyCodeFixProvider),
            "RenameTemplatePropertyCodeFixProvider.Leaf",
            changeDiagnostics: diagnostics =>
            {
                var renameAll = diagnostics.Single(d => d.Properties.ContainsKey(FixProperties.TemplateNames));
                var conflict = Diagnostic.Create(
                    renameAll.Descriptor,
                    renameAll.Location,
                    ImmutableDictionary<string, string?>.Empty
                        .Add(FixProperties.SuggestedName, "Other")
                        .Add(FixProperties.NameLogicalStart, "1")
                        .Add(FixProperties.NameLogicalLength, "1"));
                return conflictFirst ? [conflict, renameAll] : [renameAll, conflict];
            });

        Assert.Equal(Wrap(expected), updated?.ToString());
    }

    private static string Wrap(string statements) =>
        $$"""
          using Microsoft.Extensions.Logging;
          using Serilog;
          using Serilog.Context;
          class Order { public int Id { get; set; } public Order Child { get; set; } }
          class C
          {
              static Order Wrap(object value) => new();
              void M(Microsoft.Extensions.Logging.ILogger logger, NLog.Logger nlog, int id, string name, Order order)
              {
          {{statements}}
              }
          }
          """;
}
