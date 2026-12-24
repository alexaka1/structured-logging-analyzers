using System.Collections.Immutable;
using System.Reflection;
using System.Text;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Alexaka1.Analyzers.StructuredLogging.Benchmarks;

/// <param name="Document">The tree analyzed by the IDE document scenario.</param>
/// <param name="ExpectedSyntaxNodeActions">Syntax-node actions the structured logging analyzer must register.</param>
internal sealed record Workload(
    string Name,
    ImmutableArray<SyntaxTree> Trees,
    SyntaxTree Document,
    ImmutableArray<MetadataReference> References,
    AnalyzerOptions Options,
    int ExpectedSyntaxNodeActions,
    bool ExpectsDiagnostics)
{
    public CSharpCompilation CreateCompilation() =>
        CSharpCompilation.Create("AnalyzerBenchmarks", Trees, References, Workloads.CompilationOptions);
}

internal static class Workloads
{
    public static readonly IReadOnlyList<string> Names =
    [
        "Unrelated_4k",
        "NoLoggingLibrary_4k",
        "AttributedMethods_3k",
        "Constructors_3k",
        "LoggerMessageConst_480",
        "Logging_500_Clean",
        "Logging_500_Variables",
        "Logging_550_Diagnostics",
        "Project_16Files"
    ];

    // Nullable enabled like a modern SDK project; it changes how much flow analysis binding does.
    public static readonly CSharpCompilationOptions CompilationOptions = new(
        OutputKind.DynamicallyLinkedLibrary,
        nullableContextOptions: NullableContextOptions.Enable);

    private static readonly CSharpParseOptions ParseOptions = new(LanguageVersion.Latest);

    private static readonly AnalyzerOptions NoEditorConfig = new(ImmutableArray<AdditionalText>.Empty);

    private static readonly Lazy<ImmutableArray<MetadataReference>> FrameworkReferences =
        new(() => CreateReferences(includeLoggingLibraries: false));

    private static readonly Lazy<ImmutableArray<MetadataReference>> LoggingReferences =
        new(() => CreateReferences(includeLoggingLibraries: true));

    public static Workload Create(string name)
    {
        return name switch
        {
            "Unrelated_4k" => SingleFile(name, CreateUnrelatedSource(4000), LoggingReferences.Value, 4, false),
            "NoLoggingLibrary_4k" => SingleFile(name, CreateUnrelatedSource(4000), FrameworkReferences.Value, 0, false),
            "AttributedMethods_3k" => SingleFile(name, CreateAttributedMethodsSource(3000), LoggingReferences.Value, 4,
                false),
            "Constructors_3k" => SingleFile(name, CreateConstructorsSource(3000), LoggingReferences.Value, 4, false),
            "LoggerMessageConst_480" => SingleFile(name, CreateLoggerMessageConstantSource(480),
                LoggingReferences.Value, 4, false),
            "Logging_500_Clean" => SingleFile(name, CreateCleanLoggingSource(500), LoggingReferences.Value, 4, false),
            "Logging_500_Variables" => SingleFile(name, CreateVariableLoggingSource(500), LoggingReferences.Value, 4,
                false),
            "Logging_550_Diagnostics" => SingleFile(name, CreateDiagnosticLoggingSource(550), LoggingReferences.Value,
                4, true),
            "Project_16Files" => CreateProject(name, 16),
            _ => throw new ArgumentOutOfRangeException(nameof(name), name, "Unknown benchmark workload.")
        };
    }

    private static Workload SingleFile(
        string name,
        string source,
        ImmutableArray<MetadataReference> references,
        int expectedSyntaxNodeActions,
        bool expectsDiagnostics)
    {
        var tree = Parse(source, $"/0/{name}.cs");
        return new Workload(
            name,
            [tree],
            tree,
            references,
            NoEditorConfig,
            expectedSyntaxNodeActions,
            expectsDiagnostics);
    }

    private static SyntaxTree Parse(string source, string path) =>
        CSharpSyntaxTree.ParseText(source, ParseOptions, path, Encoding.UTF8);

    private static ImmutableArray<MetadataReference> CreateReferences(bool includeLoggingLibraries)
    {
        // Platform assemblies only. The host's TPA list also contains BenchmarkDotNet, Roslyn and the
        // analyzer itself, which a real consumer compilation would never reference.
        var runtimeDirectory = Path.GetDirectoryName(typeof(object).Assembly.Location);
        var trustedPlatformAssemblies = (string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!;
        var paths = new HashSet<string>(
            trustedPlatformAssemblies
                .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
                .Where(path => string.Equals(Path.GetDirectoryName(path), runtimeDirectory, StringComparison.Ordinal)),
            StringComparer.Ordinal);

        if (includeLoggingLibraries)
        {
            var pending = new Stack<Assembly>(
            [
                typeof(Serilog.Log).Assembly,
                typeof(Microsoft.Extensions.Logging.ILogger).Assembly,
                typeof(NLog.LogManager).Assembly,
                typeof(ZLogger.ZLoggerExtensions).Assembly
            ]);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            while (pending.TryPop(out var assembly))
            {
                if (!seen.Add(assembly.FullName!))
                {
                    continue;
                }

                paths.Add(assembly.Location);
                foreach (var reference in assembly.GetReferencedAssemblies())
                {
                    pending.Push(Assembly.Load(reference));
                }
            }
        }

        return paths
            .Order(StringComparer.Ordinal)
            .Select(static path => (MetadataReference)MetadataReference.CreateFromFile(path))
            .ToImmutableArray();
    }

    private static string CreateUnrelatedSource(int statementCount)
    {
        var builder = new StringBuilder();
        builder.AppendLine("using System;");
        builder.AppendLine("using System.Collections.Generic;");
        builder.AppendLine("using System.Linq;");
        builder.AppendLine("using System.Text;");
        builder.AppendLine("public sealed class Worker {");
        builder.AppendLine("private readonly List<int> _values = new();");
        builder.AppendLine("private readonly Dictionary<string, int> _lookup = new();");
        builder.AppendLine("private readonly StringBuilder _builder = new();");
        for (var i = 0; i < statementCount; i++)
        {
            if (i % 20 == 0)
            {
                if (i > 0)
                {
                    builder.AppendLine("return _builder.ToString(); }");
                }

                builder.Append("public string Run").Append(i / 20).AppendLine("(int seed, string region) {");
            }

            switch (i % 8)
            {
                case 0:
                    builder.Append("Console.WriteLine(\"Processed {0} of {1}\", ").Append(i).AppendLine(", seed);");
                    break;
                case 1:
                    builder.Append("_builder.Append(\"item-\").Append(").Append(i).AppendLine(").Append(';');");
                    break;
                case 2:
                    builder.Append("_values.Add(Math.Max(").Append(i).AppendLine(", seed));");
                    break;
                case 3:
                    builder.AppendLine("_ = string.Concat(region, seed.ToString());");
                    break;
                case 4:
                    builder.Append("_ = _lookup.TryGetValue(\"key\" + region, out var value").Append(i)
                        .Append(") ? value").Append(i).AppendLine(" : 0;");
                    break;
                case 5:
                    builder.Append("_ = string.Format(\"{0}:{1}\", region, ").Append(i).AppendLine(");");
                    break;
                case 6:
                    builder.AppendLine("_ = _values.Where(v => v > seed).Select(v => v * 2).Count();");
                    break;
                default:
                    builder.AppendLine("_ = string.IsNullOrEmpty(region.Trim());");
                    break;
            }
        }

        builder.AppendLine("return _builder.ToString(); }");
        builder.AppendLine("}");
        return builder.ToString();
    }

    private static string CreateAttributedMethodsSource(int methodCount)
    {
        var builder = new StringBuilder();
        builder.AppendLine("using System;");
        builder.AppendLine("using System.Diagnostics;");
        builder.AppendLine("using System.Runtime.CompilerServices;");
        builder.AppendLine("using Microsoft.Extensions.Logging;");
        builder.AppendLine("public static partial class Attributed {");
        builder.AppendLine("[LoggerMessage(EventId = 1, Level = LogLevel.Information, Message = \"Started\")]");
        builder.AppendLine("public static partial void Started(ILogger logger);");
        for (var i = 0; i < methodCount; i++)
        {
            switch (i % 3)
            {
                case 0:
                    builder.Append("[Obsolete(\"Use Method").Append(i + 1).Append("\")] public static void Method")
                        .Append(i).AppendLine("() { }");
                    break;
                case 1:
                    builder.Append("[MethodImpl(MethodImplOptions.NoInlining)] public static int Method").Append(i)
                        .Append("(int value) => value + ").Append(i).AppendLine(";");
                    break;
                default:
                    builder.Append("[Conditional(\"DEBUG\"), DebuggerStepThrough] public static void Method").Append(i)
                        .AppendLine("(string message) { }");
                    break;
            }
        }

        builder.AppendLine("}");
        return builder.ToString();
    }

    private static string CreateConstructorsSource(int typeCount)
    {
        var builder = new StringBuilder();
        builder.AppendLine("using System.Collections.Generic;");
        builder.AppendLine("using Microsoft.Extensions.Logging;");
        builder.AppendLine("public sealed class Logged { public Logged(ILogger<Logged> logger) { } }");
        builder.AppendLine(
            "public sealed class LoggedPrimary(ILogger<LoggedPrimary> logger) { public ILogger<LoggedPrimary> Logger { get; } = logger; }");
        for (var i = 0; i < typeCount; i++)
        {
            switch (i % 5)
            {
                case 0:
                    builder.Append("public sealed class Ctor").Append(i).Append(" { public Ctor").Append(i)
                        .AppendLine("(List<int> list, int? number, IEnumerable<string> values) { } }");
                    break;
                case 1:
                    builder.Append("public sealed class Primary").Append(i)
                        .AppendLine(
                            "(List<int> list, int? number) { public int Count => list.Count + (number ?? 0); }");
                    break;
                case 2:
                    builder.Append("public readonly struct Pair").Append(i)
                        .AppendLine("(int left, int right) { public int Sum => left + right; }");
                    break;
                case 3:
                    builder.Append("public sealed record Order").Append(i)
                        .AppendLine("(string Id, IReadOnlyList<int> Lines, ILogger Logger);");
                    break;
                default:
                    builder.Append("public readonly record struct Point").Append(i).AppendLine("(int X, int Y);");
                    break;
            }
        }

        return builder.ToString();
    }

    private static string CreateLoggerMessageConstantSource(int methodCount)
    {
        var builder = new StringBuilder();
        builder.AppendLine("using Microsoft.Extensions.Logging;");
        builder.AppendLine("public static partial class Log {");
        for (var i = 0; i < methodCount; i++)
        {
            builder.Append("private const string Message").Append(i)
                .Append(" = \"Value {Value").Append(i).AppendLine("}\";");
        }

        for (var i = 0; i < methodCount; i++)
        {
            builder.Append("[LoggerMessage(EventId = ").Append(i)
                .Append(", Level = LogLevel.Information, Message = Message").Append(i).AppendLine(")]");
            builder.Append("public static partial void Write").Append(i)
                .Append("(ILogger logger, int Value").Append(i).AppendLine(");");
        }

        builder.AppendLine("}");
        return builder.ToString();
    }

    private static string CreateCleanLoggingSource(int statementCount)
    {
        var builder = new StringBuilder();
        builder.AppendLine("using System;");
        builder.AppendLine("using Microsoft.Extensions.Logging;");
        builder.AppendLine("using Serilog.Context;");
        builder.AppendLine("using ZLogger;");
        builder.AppendLine("public sealed class Orders {");
        builder.AppendLine(
            "private static readonly Action<ILogger, int, Exception?> Processed = LoggerMessage.Define<int>(LogLevel.Information, new EventId(1), \"Processed {OrderId}\");");
        builder.AppendLine(
            "private static readonly Func<ILogger, int, IDisposable?> Scope = LoggerMessage.DefineScope<int>(\"Order {OrderId}\");");
        for (var i = 0; i < statementCount; i++)
        {
            if (i % 25 == 0)
            {
                if (i > 0)
                {
                    builder.AppendLine("}");
                }

                builder.Append("public void Run").Append(i / 25)
                    .AppendLine(
                        "(Serilog.ILogger serilog, ILogger<Orders> mel, NLog.Logger nlog, Exception ex, string region, double elapsed) {");
            }

            switch (i % 8)
            {
                case 0:
                    builder.Append("serilog.Information(\"Order {OrderId} shipped to {Region}\", ").Append(i)
                        .AppendLine(", region);");
                    break;
                case 1:
                    builder.Append("mel.LogInformation(\"Order {OrderId} took {ElapsedMs} ms\", ").Append(i)
                        .AppendLine(", elapsed);");
                    break;
                case 2:
                    builder.Append("nlog.Info(\"Order {OrderId} queued\", ").Append(i).AppendLine(");");
                    break;
                case 3:
                    builder.Append("mel.ZLogInformation(\"Order {OrderId} paid\", ").Append(i).AppendLine(");");
                    break;
                case 4:
                    builder.Append("serilog.ForContext<Orders>().Warning(ex, \"Order {OrderId} retried\", ").Append(i)
                        .AppendLine(");");
                    break;
                case 5:
                    builder.Append("using (LogContext.PushProperty(\"OrderId\", ").Append(i)
                        .AppendLine(")) { serilog.Debug(\"Pushed\"); }");
                    break;
                case 6:
                    builder.Append("using (mel.BeginScope(\"Batch {BatchId}\", ").Append(i)
                        .Append(")) { Processed(mel, ")
                        .Append(i).AppendLine(", null); }");
                    break;
                default:
                    builder.Append("Scope(mel, ").Append(i).AppendLine(")?.Dispose();");
                    break;
            }
        }

        builder.AppendLine("}}");
        return builder.ToString();
    }

    // Literal arguments take syntax-only shortcuts, so the clean workload does not cover typical calls.
    private static string CreateVariableLoggingSource(int statementCount)
    {
        var builder = new StringBuilder();
        builder.AppendLine("using System;");
        builder.AppendLine("using Microsoft.Extensions.Logging;");
        builder.AppendLine("public sealed class Orders {");
        for (var i = 0; i < statementCount; i++)
        {
            if (i % 5 == 0)
            {
                if (i > 0)
                {
                    builder.AppendLine("return total; }");
                }

                builder.Append("public int Run").Append(i / 5)
                    .AppendLine(
                        "(Serilog.ILogger serilog, ILogger<Orders> mel, NLog.Logger nlog, Exception ex, int orderId, string region) {");
                builder.AppendLine("var total = 0; var started = DateTime.UtcNow;");
                builder.AppendLine(
                    "foreach (var part in region.Split(',')) { total += part.Trim().Length + orderId; }");
                builder.AppendLine(
                    "if (string.IsNullOrEmpty(region)) { throw new ArgumentException(nameof(region)); }");
            }

            builder.AppendLine((i % 5) switch
            {
                0 => "mel.LogInformation(\"Order {OrderId} received\", orderId);",
                1 => "mel.LogError(ex, \"Order {OrderId} failed in {Region}\", orderId, region);",
                2 => "serilog.Information(\"Order {OrderId} from {Region}\", orderId, region.ToUpperInvariant());",
                3 => "nlog.Info(\"Order {OrderId} queued\", orderId);",
                _ => "mel.LogDebug(\"Order took {Elapsed}\", DateTime.UtcNow - started);"
            });
        }

        builder.AppendLine("return total; }}");
        return builder.ToString();
    }

    private static string CreateDiagnosticLoggingSource(int statementCount)
    {
        var builder = new StringBuilder();
        builder.AppendLine("using System;");
        builder.AppendLine("using Microsoft.Extensions.Logging;");
        builder.AppendLine("using Serilog.Context;");
        builder.AppendLine("public sealed class Payload { public int Id { get; set; } }");
        builder.AppendLine("public sealed class Other { }");
        builder.AppendLine("public sealed class Program {");
        for (var i = 0; i < statementCount; i++)
        {
            if (i % 22 == 0)
            {
                if (i > 0)
                {
                    builder.AppendLine("}");
                }

                builder.Append("public void Run").Append(i / 22)
                    .AppendLine(
                        "(Serilog.ILogger serilog, ILogger mel, NLog.Logger nlog, Payload payload, Exception ex, string region) {");
            }

            switch (i % 11)
            {
                case 0: // AASL0009
                    builder.Append("serilog.Information(\"Order {orderId} failed\", ").Append(i).AppendLine(");");
                    break;
                case 1: // AASL0001
                    builder.Append("serilog.Information(\"Payload {Payload}\", new { Id = ").Append(i)
                        .AppendLine(" });");
                    break;
                case 2: // AASL0002
                    builder.AppendLine("serilog.Information(\"Payload {Payload}\", payload);");
                    break;
                case 3: // AASL0005
                    builder.AppendLine("mel.LogError(\"Failed {Error}\", ex);");
                    break;
                case 4: // AASL0011
                    builder.Append("mel.LogInformation(\"Order {OrderId} processed.\", ").Append(i).AppendLine(");");
                    break;
                case 5: // AASL0008
                    builder.Append("nlog.Info(\"Order {0} queued\", ").Append(i).AppendLine(");");
                    break;
                case 6: // AASL0006
                    builder.Append("serilog.Information(\"{OrderId} {OrderId}\", ").Append(i).Append(", ").Append(i)
                        .AppendLine(");");
                    break;
                case 7: // AASL0007
                    builder.AppendLine("mel.LogInformation($\"Order {region} shipped\");");
                    break;
                case 8: // AASL0010 + AASL0003
                    builder.AppendLine("using (LogContext.PushProperty(\"order_id\", payload)) { }");
                    break;
                case 9: // AASL0004
                    builder.Append("serilog.ForContext<Other>().Information(\"Order {OrderId}\", ").Append(i)
                        .AppendLine(");");
                    break;
                default: // AASL0009 through named, reordered arguments
                    builder.Append(
                            "mel.Log(exception: ex, message: \"Order {orderId} failed\", logLevel: LogLevel.Warning, args: new object[] { ")
                        .Append(i).AppendLine(" });");
                    break;
            }
        }

        builder.AppendLine("}}");
        return builder.ToString();
    }

    private static Workload CreateProject(string name, int fileCount)
    {
        const string globals = """
                               global using AliasedLogger = Microsoft.Extensions.Logging.ILogger<Other>;
                               global using AliasedLogMessageAttribute = Microsoft.Extensions.Logging.LoggerMessageAttribute;
                               public sealed class Other { }
                               """;

        // Generated trees must be skipped; these calls would otherwise report AASL0009 and AASL0011.
        const string generated = """
                                 // <auto-generated/>
                                 using Microsoft.Extensions.Logging;
                                 internal static class GeneratedLogging
                                 {
                                     public static void Write(ILogger logger, int orderId) =>
                                         logger.LogInformation("Order {orderId} written.", orderId);
                                 }
                                 """;

        var builder = ImmutableArray.CreateBuilder<SyntaxTree>(fileCount + 2);
        builder.Add(Parse(globals, "/0/Globals.cs"));
        builder.Add(Parse(generated, "/0/Generated/Logging.g.cs"));
        for (var i = 0; i < fileCount; i++)
        {
            var text = $$"""
                         using System;
                         using System.Collections.Generic;
                         using System.Linq;
                         using Microsoft.Extensions.Logging;

                         namespace Project.Services;

                         public partial class Service{{i}}
                         {
                             private readonly List<int> _values = new();

                             public Service{{i}}(List<int> list, int? count, IEnumerable<string> values) { }

                             [Obsolete]
                             public static void Ignored{{i}}() { }

                             public int Sum(string region) => _values.Where(v => v > region.Length).Sum();
                         }

                         public partial class LoggedService{{i}}
                         {
                             public LoggedService{{i}}(AliasedLogger logger) { }

                             [AliasedLogMessage(EventId = {{i}}, Level = LogLevel.Information, Message = "Order {orderId}.")]
                             public static partial void Write{{i}}(ILogger logger, int orderId);
                         }

                         public sealed class Worker{{i}}(ILogger<Worker{{i}}> logger)
                         {
                             public void Run(int id, string region)
                             {
                                 logger.LogInformation("Worker {WorkerId} saw {legacy_id} in {Region}", id, id, region);
                                 logger.LogWarning("Worker {WorkerId} saw {legacy_name}", id, region);
                                 Console.WriteLine("Worker {0} done", id);
                             }
                         }
                         """;
            builder.Add(Parse(text, $"/0/Services/Service{i}.cs"));
        }

        var trees = builder.ToImmutable();
        const string editorConfig = """
                                    [*.cs]
                                    dotnet_code_quality.AASL.ignored_properties_regex = ^legacy_
                                    dotnet_code_quality.AASL0009.property_naming = pascal_case
                                    """;
        return new Workload(
            name,
            trees,
            trees[2 + (fileCount / 2)],
            LoggingReferences.Value,
            new AnalyzerOptions(
                ImmutableArray<AdditionalText>.Empty,
                new EditorConfigOptionsProvider(trees, editorConfig, "/0/.editorconfig")),
            4,
            true);
    }
}
