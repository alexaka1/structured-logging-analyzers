using System.Collections.Immutable;
using System.Text;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Alexaka1.Analyzers.StructuredLogging.Benchmarks;

internal static class Workloads
{
    public static readonly IReadOnlyList<string> AllNames =
    [
        "Unrelated_4k",
        "Attributed_3k",
        "GenericCtors_3k",
        "LoggerMsgConst_480",
        "Logging_500_Clean",
        "Logging_500_Diagnostics",
        "MultiFileAlias_16"
    ];

    private static readonly CSharpParseOptions ParseOptions = new(LanguageVersion.Latest);
    private static readonly CSharpCompilationOptions CompilationOptions = new(OutputKind.DynamicallyLinkedLibrary);

    public static ImmutableArray<MetadataReference> CreateReferences()
    {
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") is string tpa)
        {
            foreach (var path in tpa.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                paths.Add(path);
            }
        }

        AddAssembly(paths, typeof(object));
        AddAssembly(paths, typeof(Serilog.Log));
        AddAssembly(paths, typeof(Serilog.Context.LogContext));
        AddAssembly(paths, typeof(Serilog.ILogger));
        AddAssembly(paths, typeof(Microsoft.Extensions.Logging.ILogger));
        AddAssembly(paths, typeof(Microsoft.Extensions.Logging.LoggerExtensions));
        AddAssembly(paths, typeof(NLog.LogManager));
        AddAssembly(paths, typeof(ZLogger.ZLoggerExtensions));

        return paths
            .Select(static path => (MetadataReference)MetadataReference.CreateFromFile(path))
            .ToImmutableArray();
    }

    public static CSharpCompilation CreateCompilation(
        ImmutableArray<SyntaxTree> trees,
        ImmutableArray<MetadataReference> references)
    {
        return CSharpCompilation.Create("AnalyzerBenchmarks", trees, references, CompilationOptions);
    }

    public static ImmutableArray<SyntaxTree> CreateTrees(string workload)
    {
        return workload switch
        {
            "Unrelated_4k" => ImmutableArray.Create(
                CSharpSyntaxTree.ParseText(CreateUnrelatedSource(4000), ParseOptions, "/0/Unrelated.cs")),
            "Attributed_3k" => ImmutableArray.Create(
                CSharpSyntaxTree.ParseText(CreateAttributedMethodsSource(3000), ParseOptions, "/0/Attributed.cs")),
            "GenericCtors_3k" => ImmutableArray.Create(
                CSharpSyntaxTree.ParseText(CreateGenericConstructorsSource(3000), ParseOptions, "/0/GenericCtors.cs")),
            "LoggerMsgConst_480" => ImmutableArray.Create(
                CSharpSyntaxTree.ParseText(CreateLoggerMessageConstantSource(480), ParseOptions, "/0/LoggerMsgConst.cs")),
            "Logging_500_Clean" => ImmutableArray.Create(
                CSharpSyntaxTree.ParseText(CreateCleanLoggingSource(500), ParseOptions, "/0/LoggingClean.cs")),
            "Logging_500_Diagnostics" => ImmutableArray.Create(
                CSharpSyntaxTree.ParseText(CreateDiagnosticLoggingSource(500), ParseOptions, "/0/LoggingDiagnostics.cs")),
            "MultiFileAlias_16" => CreateMultiFileAliasTrees(16),
            _ => throw new ArgumentOutOfRangeException(nameof(workload), workload, "Unknown benchmark workload.")
        };
    }

    private static void AddAssembly(HashSet<string> paths, Type type)
    {
        if (!string.IsNullOrEmpty(type.Assembly.Location))
        {
            paths.Add(type.Assembly.Location);
        }
    }

    private static string CreateUnrelatedSource(int callCount)
    {
        var builder = new StringBuilder();
        builder.AppendLine("using System;");
        builder.AppendLine("public static class Program {");
        builder.AppendLine("public static void Main() {");
        for (var i = 0; i < callCount; i++)
        {
            builder.Append("Console.WriteLine(").Append(i).AppendLine(");");
        }

        builder.AppendLine("}}");
        return builder.ToString();
    }

    private static string CreateAttributedMethodsSource(int methodCount)
    {
        var builder = new StringBuilder();
        builder.AppendLine("using System;");
        builder.AppendLine("using Microsoft.Extensions.Logging;");
        builder.AppendLine("public static partial class Log {");
        builder.AppendLine("[LoggerMessage(EventId = 1, Level = LogLevel.Information, Message = \"Started\")]");
        builder.AppendLine("public static partial void Started(ILogger logger);");
        for (var i = 0; i < methodCount; i++)
        {
            builder.Append("[Obsolete] public static void Method").Append(i).AppendLine("() { }");
        }

        builder.AppendLine("}");
        return builder.ToString();
    }

    private static string CreateGenericConstructorsSource(int classCount)
    {
        var builder = new StringBuilder();
        builder.AppendLine("using System.Collections.Generic;");
        builder.AppendLine("using Microsoft.Extensions.Logging;");
        builder.AppendLine("public class Logged { public Logged(ILogger<Logged> logger) { } }");
        for (var i = 0; i < classCount; i++)
        {
            builder.Append("public class C").Append(i)
                .Append(" { public C").Append(i)
                .AppendLine("(List<int> list, int? number, IEnumerable<string> values) { } }");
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

    private static string CreateCleanLoggingSource(int callCount)
    {
        var builder = new StringBuilder();
        builder.AppendLine("using Serilog;");
        builder.AppendLine("public static class Program {");
        builder.AppendLine("public static void Main() {");
        for (var i = 0; i < callCount; i++)
        {
            builder.Append("Log.Logger.Information(\"Value {Value").Append(i)
                .Append("}\", ").Append(i).AppendLine(");");
        }

        builder.AppendLine("}}");
        return builder.ToString();
    }

    private static string CreateDiagnosticLoggingSource(int callCount)
    {
        var builder = new StringBuilder();
        builder.AppendLine("using System;");
        builder.AppendLine("using Microsoft.Extensions.Logging;");
        builder.AppendLine("using Serilog;");
        builder.AppendLine("public sealed class Payload { public int Id { get; set; } }");
        builder.AppendLine("public static class Program {");
        builder.AppendLine("public static void Run(Microsoft.Extensions.Logging.ILogger mel, NLog.Logger nlog, Payload payload, Exception ex) {");
        for (var i = 0; i < callCount; i++)
        {
            switch (i % 4)
            {
                case 0:
                    builder.Append("Log.Logger.Information(\"Order {orderId").Append(i)
                        .Append("} failed.\", ").Append(i).AppendLine(");");
                    break;
                case 1:
                    builder.Append("Log.Logger.Information(\"Payload {Item").Append(i)
                        .AppendLine("}\", payload);");
                    break;
                case 2:
                    builder.Append("mel.LogError(\"Failed {Error").Append(i)
                        .AppendLine("}.\", ex);");
                    break;
                default:
                    builder.Append("nlog.Info(\"Processed {itemName").Append(i)
                        .Append("} for {Order").Append(i)
                        .Append("}.\", ").Append(i).AppendLine(", payload);");
                    break;
            }
        }

        builder.AppendLine("}}");
        return builder.ToString();
    }

    private static ImmutableArray<SyntaxTree> CreateMultiFileAliasTrees(int fileCount)
    {
        const string globals = """
                               global using AliasedLogger = Microsoft.Extensions.Logging.ILogger<Other>;
                               global using AliasedLogMessageAttribute = Microsoft.Extensions.Logging.LoggerMessageAttribute;
                               public sealed class Other { }
                               """;

        var builder = ImmutableArray.CreateBuilder<SyntaxTree>(fileCount + 1);
        builder.Add(CSharpSyntaxTree.ParseText(globals, ParseOptions, "/0/Globals.cs"));
        for (var i = 0; i < fileCount; i++)
        {
            var text = $$"""
                         using System;
                         using System.Collections.Generic;
                         using Microsoft.Extensions.Logging;

                         public partial class Service{{i}}
                         {
                             public Service{{i}}(List<int> list, int? count, IEnumerable<string> values) { }

                             [Obsolete]
                             public static void Ignored{{i}}() { }
                         }

                         public partial class LoggedService{{i}}
                         {
                             public LoggedService{{i}}(AliasedLogger logger) { }

                             [AliasedLogMessage(EventId = {{i}}, Level = LogLevel.Information, Message = "Order {orderId}.")]
                             public static partial void Write{{i}}(ILogger logger, int orderId);
                         }
                         """;
            builder.Add(CSharpSyntaxTree.ParseText(text, ParseOptions, $"/0/Service{i}.cs"));
        }

        return builder.ToImmutable();
    }
}
