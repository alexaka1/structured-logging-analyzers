using Alexaka1.Analyzers.StructuredLogging.Recognition;
using Alexaka1.Analyzers.StructuredLogging.Tests.Infrastructure;

using Microsoft.CodeAnalysis.CSharp;

using Xunit;

namespace Alexaka1.Analyzers.StructuredLogging.Tests;

public sealed class IdentifierTokenIndexTests
{
    [Fact]
    public void Concurrent_callers_build_the_index_once()
    {
        const int threadCount = 8;
        var members = string.Concat(Enumerable.Range(0, 20_000).Select(i => $"const string Message{i} = \"\";\n"));
        var (compilation, _, _) = AnalyzerTestHost.CreateCompilation(
            $"class Log {{ {members} }}",
            editorConfig: null,
            LanguageVersion.Latest);
        var type = compilation.GetTypeByMetadataName("Log")!;
        _ = MeasureGetTokens(new IdentifierTokenIndex());
        var singleBuild = MeasureGetTokens(new IdentifierTokenIndex());

        var index = new IdentifierTokenIndex();
        var allocated = new long[threadCount];
        using var barrier = new Barrier(threadCount);
        var threads = Enumerable.Range(0, threadCount).Select(i => new Thread(() =>
        {
            barrier.SignalAndWait();
            allocated[i] = MeasureGetTokens(index);
        })).ToArray();
        foreach (var thread in threads)
        {
            thread.Start();
        }

        foreach (var thread in threads)
        {
            thread.Join();
        }

        Assert.InRange(allocated.Sum(), singleBuild / 2, singleBuild * 3 / 2);

        long MeasureGetTokens(IdentifierTokenIndex target)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            _ = target.GetTokens(type, CancellationToken.None);
            return GC.GetAllocatedBytesForCurrentThread() - before;
        }
    }

    [Fact]
    public void Cancelled_caller_does_not_affect_later_callers()
    {
        var (compilation, _, _) = AnalyzerTestHost.CreateCompilation(
            "partial class Log { const string Message = \"\"; } partial class Log { string M() => Message; }",
            editorConfig: null,
            LanguageVersion.Latest);
        var type = compilation.GetTypeByMetadataName("Log")!;
        var index = new IdentifierTokenIndex();

        Assert.ThrowsAny<OperationCanceledException>(() => index.GetTokens(type, new CancellationToken(true)));

        Assert.Equal(2, index.GetTokens(type, TestContext.Current.CancellationToken)["Message"].Count);
    }
}
