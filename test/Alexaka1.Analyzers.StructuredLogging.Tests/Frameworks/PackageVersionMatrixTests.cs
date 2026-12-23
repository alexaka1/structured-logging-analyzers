using Alexaka1.Analyzers.StructuredLogging.Tests.Infrastructure;

using Xunit;

namespace Alexaka1.Analyzers.StructuredLogging.Tests.Frameworks;

public sealed class PackageVersionMatrixTests
{
    public static TheoryData<string> SerilogVersions() => Theory(PackageVersionMatrix.Serilog);

    public static TheoryData<string> NLogVersions() => Theory(PackageVersionMatrix.NLog);

    public static TheoryData<string> NLog6Versions() =>
        Theory(PackageVersionMatrix.NLog.Where(v => v.StartsWith("6.", StringComparison.Ordinal)));

    public static TheoryData<string> MelVersions() => Theory(PackageVersionMatrix.MicrosoftExtensionsLogging);

    public static TheoryData<string> ZLoggerFormatStringVersions() => Theory(PackageVersionMatrix.ZLoggerFormatString);

    public static TheoryData<string> ZLoggerInterpolatedVersions() => Theory(PackageVersionMatrix.ZLoggerInterpolated);

    [Theory]
    [MemberData(nameof(SerilogVersions))]
    public Task Serilog_named_property_is_recognized(string version)
    {
        return AnalyzerTestHost.VerifyPackageVersionAsync(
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
            PackageVersionMatrix.SerilogId,
            version);
    }

    [Theory]
    [MemberData(nameof(SerilogVersions))]
    public Task Serilog_concrete_logger_context_type_is_checked(string version)
    {
        return AnalyzerTestHost.VerifyPackageVersionAsync(
            /*lang=csharp*/ """
                            using Serilog;
                            using Serilog.Core;
                            public class Other { }
                            public class Orders
                            {
                                private static readonly Logger Root = new LoggerConfiguration().CreateLogger();
                                private static readonly ILogger Wrong = {|AASL0004:Root.ForContext<Other>()|};
                                private static readonly ILogger Matching = Root.ForContext<Orders>();
                            }
                            """,
            PackageVersionMatrix.SerilogId,
            version);
    }

    [Theory]
    [MemberData(nameof(SerilogVersions))]
    public Task Serilog_push_property_is_recognized(string version)
    {
        return AnalyzerTestHost.VerifyPackageVersionAsync(
            /*lang=csharp*/ """
                            using Serilog.Context;
                            class C
                            {
                                void M()
                                {
                                    using (LogContext.PushProperty({|AASL0010:"test"|}, 1)) { }
                                }
                            }
                            """,
            PackageVersionMatrix.SerilogId,
            version);
    }

    [Theory]
    [MemberData(nameof(NLogVersions))]
    public Task NLog_named_property_is_recognized(string version)
    {
        return AnalyzerTestHost.VerifyPackageVersionAsync(
            /*lang=csharp*/ """
                            using NLog;
                            class C
                            {
                                void M(Logger logger)
                                {
                                    logger.Info("{|AASL0009:{myProperty}|}", System.Guid.NewGuid());
                                }
                            }
                            """,
            PackageVersionMatrix.NLogId,
            version);
    }

    [Theory]
    [MemberData(nameof(NLogVersions))]
    public Task NLog_overloads_without_values_are_recognized(string version)
    {
        return AnalyzerTestHost.VerifyPackageVersionAsync(
            /*lang=csharp*/ """
                            using System;
                            using NLog;
                            class C
                            {
                                void M(Logger logger, ILogger contract, Exception ex, int id)
                                {
                                    logger.Info({|AASL0007:$"User {id}"|});
                                    contract.Info({|AASL0007:$"User {id}"|});
                                    logger.Error(ex, {|AASL0007:$"User {id}"|});
                                }
                            }
                            """,
            PackageVersionMatrix.NLogId,
            version);
    }

    [Theory]
    [MemberData(nameof(NLog6Versions))]
    public Task NLog_6_concrete_logger_analyzes_four_argument_array_overload(string version)
    {
        // Under the Roslyn 4.8 test host, this selects the params object[] overload.
        // Modern-host C# 13 `params ReadOnlySpan<object?>` diagnostics and code fixes
        // are covered in PackageAndPerformanceTests.
        return AnalyzerTestHost.VerifyPackageVersionAsync(
            /*lang=csharp*/ """
                            using System;
                            using NLog;
                            class C
                            {
                                void M(Logger logger, Exception ex)
                                {
                                    logger.Info("{A} {B} {C} {D}", 1, 2, 3, {|AASL0005:ex|});
                                    logger.Info("{A} {B} {C} {|AASL0001:{D}|}", 1, 2, 3, new { Value = 5 });
                                }
                            }
                            """,
            PackageVersionMatrix.NLogId,
            version);
    }

    // NLog before 4.5 formats with string.Format, which fails on named holes.
    [Fact]
    public Task NLog_without_message_templates_keeps_positional_holes() =>
        AnalyzerTestHost.VerifyAsync(
            """
            namespace NLog
            {
                public class Logger
                {
                    public void Info(string message) { }
                    public void Info(string message, string argument) { }
                }
            }
            class C
            {
                void M(NLog.Logger logger, string name)
                {
                    logger.Info("Order {0} saved", name);
                    logger.Info({|AASL0007:$"Order {name} saved"|});
                }
            }
            """,
            references: NuGetPackageResolver.GetReferences(
                (PackageVersionMatrix.SerilogId, PackageVersionMatrix.Serilog3)),
            requireSuccessfulCompilation: true);

    [Theory]
    [MemberData(nameof(NLogVersions))]
    public Task NLog_interface_overload_without_template_attribute_is_recognized(string version) =>
        AnalyzerTestHost.VerifyPackageVersionAsync(
            """
            class C
            {
                void M(NLog.ILogger logger, bool ok) { logger.Error("Ok {|AASL0009:{isOk}|}", ok); }
            }
            """,
            PackageVersionMatrix.NLogId,
            version);

    // NLog 4 has no template attribute on the overloads that take one string, number, or object.
    [Theory]
    [InlineData("""logger.Info("User {|AASL0009:{userName}|} signed in", name);""")]
    [InlineData("""logger.Info("Order {|AASL0008:{0}|} saved{|AASL0011:.|}", id);""")]
    [InlineData("""logger.Info({|AASL0007:$"User {id}"|}, name);""")]
    [InlineData("""logger.Info("Failed {why}", ex);""")]
    public Task NLog_4_single_value_overloads_are_recognized(string statement) =>
        AnalyzerTestHost.VerifyPackageVersionAsync(
            $$"""
              using System;
              class C
              {
                  void M(NLog.Logger logger, string name, int id, Exception ex) { {{statement}} }
              }
              """,
            PackageVersionMatrix.NLogId,
            PackageVersionMatrix.NLog4);

    [Theory]
    [MemberData(nameof(MelVersions))]
    public Task Microsoft_extensions_logging_named_property_is_recognized(string version)
    {
        return AnalyzerTestHost.VerifyPackageVersionAsync(
            /*lang=csharp*/ """
                            using Microsoft.Extensions.Logging;
                            class C
                            {
                                void M(ILogger logger)
                                {
                                    logger.LogInformation("{|AASL0009:{myProperty}|}", 1);
                                }
                            }
                            """,
            PackageVersionMatrix.MelId,
            version);
    }

    [Theory]
    [MemberData(nameof(MelVersions))]
    public Task LoggerMessage_classic_constructor_is_recognized(string version)
    {
        return AnalyzerTestHost.VerifyPackageVersionAsync(
            /*lang=csharp*/ """
                            using Microsoft.Extensions.Logging;
                            public static partial class Log
                            {
                                [LoggerMessage(1, LogLevel.Information, "Processing {|AASL0009:{orderId}|}")]
                                public static partial void ProcessingOrder(ILogger logger, int orderId);
                            }
                            """,
            PackageVersionMatrix.MelId,
            version);
    }

    [Theory]
    [MemberData(nameof(ZLoggerFormatStringVersions))]
    public Task ZLogger_format_string_is_recognized(string version)
    {
        return AnalyzerTestHost.VerifyPackageVersionAsync(
            /*lang=csharp*/ """
                            using Microsoft.Extensions.Logging;
                            using ZLogger;
                            class A
                            {
                                public A(ILogger<A> log)
                                {
                                    log.ZLogInformation("{0}{|AASL0011:.|}", 1);
                                }
                            }
                            """,
            PackageVersionMatrix.ZLoggerId,
            version);
    }

    [Theory]
    [MemberData(nameof(ZLoggerInterpolatedVersions))]
    public async Task ZLogger_interpolated_call_compiles_without_template_rules(string version)
    {
        var source = /*lang=csharp*/ """
                                     using Microsoft.Extensions.Logging;
                                     using ZLogger;
                                     class A
                                     {
                                         public A(ILogger<A> log)
                                         {
                                             var name = "n";
                                             log.ZLogInformation($"Hello {name}");
                                         }
                                     }
                                     """;
        var references = NuGetPackageResolver.GetReferences((PackageVersionMatrix.ZLoggerId, version));
        var diagnostics = await AnalyzerTestHost.GetDiagnosticsAsync(
            source,
            references: references,
            requireSuccessfulCompilation: true);
        Assert.DoesNotContain(diagnostics, d => d.Id.StartsWith("AASL", StringComparison.Ordinal));
    }

    [Theory]
    [MemberData(nameof(ZLoggerInterpolatedVersions))]
    public async Task ZLogger_message_attribute_is_not_treated_as_logger_message(string version)
    {
        var source = /*lang=csharp*/ """
                                     using Microsoft.Extensions.Logging;
                                     using ZLogger;
                                     static partial class Log
                                     {
                                         [ZLoggerMessage(LogLevel.Information, "Hello {name}")]
                                         public static partial void Hello(ILogger logger, string name);
                                     }
                                     """;
        var references = NuGetPackageResolver.GetReferences((PackageVersionMatrix.ZLoggerId, version));
        var diagnostics = await AnalyzerTestHost.GetDiagnosticsAsync(
            source,
            references: references,
            requireSuccessfulCompilation: true);
        Assert.DoesNotContain(diagnostics, d => d.Id is "AASL0009" or "AASL0011");
    }

    [Fact]
    public void Matrix_covers_default_host_libraries()
    {
        Assert.Contains(
            PackageVersionMatrix.TestProjectVersion(PackageVersionMatrix.SerilogId),
            PackageVersionMatrix.Serilog);
        Assert.Contains(
            PackageVersionMatrix.TestProjectVersion(PackageVersionMatrix.NLogId),
            PackageVersionMatrix.NLog);
        var loggingVersion = typeof(Microsoft.Extensions.Logging.ILogger).Assembly.GetName().Version!;
        Assert.Contains(PackageVersionMatrix.MicrosoftExtensionsLogging,
            version => Version.Parse(version).Major == loggingVersion.Major);
        Assert.Contains(
            PackageVersionMatrix.TestProjectVersion(PackageVersionMatrix.ZLoggerId),
            PackageVersionMatrix.ZLoggerFormatString);
    }

    private static TheoryData<string> Theory(IEnumerable<string> versions)
    {
        var data = new TheoryData<string>();
        foreach (var version in versions)
        {
            data.Add(version);
        }

        return data;
    }
}
