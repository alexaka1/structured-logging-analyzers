using System.Collections.Immutable;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

using Alexaka1.Analyzers.StructuredLogging.CodeFixes;
using Alexaka1.Analyzers.StructuredLogging.Recognition;
using Alexaka1.Analyzers.StructuredLogging.Tests.Infrastructure;

using Xunit;

namespace Alexaka1.Analyzers.StructuredLogging.Tests.SourceGenerated;

public sealed class LoggerMessageAnalyzerTests
{
    [Theory]
    [InlineData("message: \"Processing {|AASL0009:{orderId}|}\", level: LogLevel.Information, eventId: 1")]
    [InlineData("level: LogLevel.Information, message: \"Processing {|AASL0009:{orderId}|}\", eventId: 1")]
    [InlineData("eventId: 1, LogLevel.Information, message: \"Processing {|AASL0009:{orderId}|}\"")]
    [InlineData("LogLevel.Information, \"Processing {|AASL0009:{orderId}|}\", EventId = 1, EventName = \"{name}\"")]
    [InlineData("1, LogLevel.Information, \"{ignored}\", Message = \"Processing {|AASL0009:{orderId}|}\"")]
    [InlineData("1, LogLevel.Information, \"Processing {|AASL0009:{orderId}|}\", SkipEnabledCheck = true")]
    public async Task Attribute_argument_order_does_not_change_which_text_is_the_template(string arguments)
    {
        await AnalyzerTestHost.VerifyAsync($$"""
                                             using Microsoft.Extensions.Logging;
                                             static partial class Log
                                             {
                                                 [LoggerMessage({{arguments}})]
                                                 static partial void Processing(ILogger logger, int orderId);
                                             }
                                             """);
    }

    [Theory]
    [InlineData("ILogger")]
    [InlineData("ConcreteLogger")]
    public async Task Ambiguous_logger_message_symbols_preserve_attribute_and_parameter_binding(string loggerType)
    {
        var references = AmbiguousLoggingReferences();
        var markedSource = $$"""
                             extern alias First;
                             using First::Microsoft.Extensions.Logging;
                             using Message = First::Microsoft.Extensions.Logging.LoggerMessageAttribute;
                             class Log
                             {
                                 [Message(Message = "Value {|AASL0009:{value}|}{|AASL0011:.|}")]
                                 public static void Write({{loggerType}} logger, LogLevel level, int value) { }
                             }
                             """;
        var (source, expected) = Markup.Parse(markedSource);
        var (compilation, tree, _) = AnalyzerTestHost.CreateCompilation(
            source, null, LanguageVersion.Latest, references: references);
        Assert.DoesNotContain(compilation.GetDiagnostics(TestContext.Current.CancellationToken),
            diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
        var known = KnownSymbols.Resolve(compilation, TestContext.Current.CancellationToken);
        Assert.Null(known.LoggerMessageAttribute);
        Assert.Null(known.Logger);
        Assert.Null(known.LogLevel);
        var declaration = Assert.Single(tree.GetRoot(TestContext.Current.CancellationToken).DescendantNodes()
            .OfType<MethodDeclarationSyntax>());
        var method = compilation.GetSemanticModel(tree)
            .GetDeclaredSymbol(declaration, TestContext.Current.CancellationToken)!;

        var parameters = LoggerMessageParameterMapper.Classify(method, known);
        Assert.Equal("logger", parameters.Logger?.Name);
        Assert.Equal("level", parameters.LogLevel?.Name);
        Assert.Equal("value", Assert.Single(parameters.TemplateParameters).Name);

        await AnalyzerTestHost.VerifyAsync(
            source, expected, references: references, requireSuccessfulCompilation: true);
    }

    [Theory]
    [InlineData("Define")]
    [InlineData("DefineScope")]
    public void Ambiguous_logger_message_define_is_recognized(string methodName)
    {
        var (compilation, tree, _) = AnalyzerTestHost.CreateCompilation(
            $$"""
              extern alias First;
              class C { void M() { First::Microsoft.Extensions.Logging.LoggerMessage.{{methodName}}("Started"); } }
              """, null, LanguageVersion.Latest, references: AmbiguousLoggingReferences());
        Assert.DoesNotContain(compilation.GetDiagnostics(TestContext.Current.CancellationToken),
            diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
        var known = KnownSymbols.Resolve(compilation, TestContext.Current.CancellationToken);
        Assert.Null(known.LoggerMessage);
        var invocation = Assert.Single(tree.GetRoot(TestContext.Current.CancellationToken).DescendantNodes()
            .OfType<InvocationExpressionSyntax>());
        var method = (IMethodSymbol)compilation.GetSemanticModel(tree)
            .GetSymbolInfo(invocation, TestContext.Current.CancellationToken).Symbol!;

        Assert.True(LoggerMessageParameterMapper.IsLoggerMessageDefine(method, known));
    }

    private static ImmutableArray<MetadataReference> AmbiguousLoggingReferences()
    {
        var references = NuGetPackageResolver.GetReferences();
        const string stub = """
                            namespace Microsoft.Extensions.Logging
                            {
                                public interface ILogger { }
                                public class ConcreteLogger : ILogger { }
                                public enum LogLevel { Information }
                                public class LoggerMessageAttribute : System.Attribute
                                {
                                    public string Message { get; set; }
                                }
                                public static class LoggerMessage
                                {
                                    public static void Define(string formatString) { }
                                    public static void DefineScope(string formatString) { }
                                }
                            }
                            """;
        var first = CSharpCompilation.Create("First",
            [CSharpSyntaxTree.ParseText(stub, cancellationToken: TestContext.Current.CancellationToken)], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        return references.Add(first.ToMetadataReference(aliases: ["First"]))
            .Add(first.WithAssemblyName("Second").ToMetadataReference(aliases: ["Second"]));
    }

    [Fact]
    public Task Static_partial_named_message_trailing_period()
    {
        return AnalyzerTestHost.VerifyAsync( /*lang=csharp*/ """
                                                             using Microsoft.Extensions.Logging;
                                                             public static partial class Log
                                                             {
                                                                 [LoggerMessage(EventId = 1, Level = LogLevel.Information, Message = "Processing {|AASL0009:{orderId}|}{|AASL0011:.|}")]
                                                                 public static partial void ProcessingOrder(ILogger logger, int orderId);
                                                             }
                                                             """);
    }

    [Fact]
    public Task Extension_method()
    {
        return AnalyzerTestHost.VerifyAsync( /*lang=csharp*/ """
                                                             using Microsoft.Extensions.Logging;
                                                             public static partial class Log
                                                             {
                                                                 [LoggerMessage(EventId = 1, Level = LogLevel.Information, Message = "Processing {|AASL0009:{orderId}|}")]
                                                                 public static partial void ProcessingOrder(this ILogger logger, int orderId);
                                                             }
                                                             """);
    }

    [Fact]
    public Task SemanticConventions_name_is_valid_for_template_naming_and_warns_on_generated_logging()
    {
        return AnalyzerTestHost.VerifyAsync(
            /*lang=csharp*/ """
                            using Microsoft.Extensions.Logging;
                            public static partial class Log
                            {
                                [{|AASL0012:LoggerMessage|}(EventId = 1, Level = LogLevel.Information, Message = "Call {http.request.method}")]
                                public static partial void RequestStarted(ILogger logger, string method);
                            }
                            """,
            editorConfig: "dotnet_code_quality.AASL.property_naming = semantic_conventions");
    }

    [Fact]
    public Task SemanticConventions_pascal_name_is_flagged()
    {
        return AnalyzerTestHost.VerifyAsync(
            /*lang=csharp*/ """
                            using Microsoft.Extensions.Logging;
                            public static partial class Log
                            {
                                [LoggerMessage(EventId = 1, Level = LogLevel.Information, Message = "Order {|AASL0009:{OrderId}|} started")]
                                public static partial void OrderStarted(ILogger logger, string orderId);
                            }
                            """,
            editorConfig: "dotnet_code_quality.AASL.property_naming = semantic_conventions");
    }

    [Fact]
    public Task SemanticConventions_does_not_warn_on_logger_message_without_holes()
    {
        return AnalyzerTestHost.VerifyAsync(
            /*lang=csharp*/ """
                            using Microsoft.Extensions.Logging;
                            public static partial class Log
                            {
                                [LoggerMessage(EventId = 1, Level = LogLevel.Information, Message = "Started")]
                                public static partial void Started(ILogger logger);
                            }
                            """,
            editorConfig: "dotnet_code_quality.AASL.property_naming = semantic_conventions");
    }

    [Theory]
    [InlineData("{count}", "count")]
    [InlineData("{|AASL0009:{userId}|}", "userId")]
    [InlineData("{|AASL0009:{HttpRequestMethod}|}", "httpRequestMethod")]
    public Task SemanticConventions_identifier_suggestions_do_not_warn_on_generated_logging(
        string message, string parameter)
    {
        return AnalyzerTestHost.VerifyAsync(
            /*lang=csharp*/ $$"""
                              using Microsoft.Extensions.Logging;
                              public static partial class Log
                              {
                                  [LoggerMessage(EventId = 1, Level = LogLevel.Information, Message = "{{message}}")]
                                  public static partial void Started(ILogger logger, string {{parameter}});
                              }
                              """,
            editorConfig: "dotnet_code_quality.AASL.property_naming = semantic_conventions");
    }

    [Theory]
    [InlineData("null")]
    [InlineData("UnknownMessage")]
    public Task SemanticConventions_unresolved_message_does_not_warn_on_generated_logging(string expression)
    {
        return AnalyzerTestHost.VerifyAsync(
            /*lang=csharp*/ $$"""
                              using Microsoft.Extensions.Logging;
                              public static partial class Log
                              {
                                  [LoggerMessage(EventId = 1, Level = LogLevel.Information, Message = {{expression}})]
                                  public static partial void Started(ILogger logger);
                              }
                              """,
            editorConfig: "dotnet_code_quality.AASL.property_naming = semantic_conventions");
    }

    [Fact]
    public Task SemanticConventions_multiple_dotted_suggestions_report_once_on_attribute_name()
    {
        return AnalyzerTestHost.VerifyAsync(
            /*lang=csharp*/ """
                            using Microsoft.Extensions.Logging;
                            public static partial class Log
                            {
                                [{|AASL0012:LoggerMessage|}(EventId = 1, Level = LogLevel.Information, Message = "{count} {|AASL0009:{Http.RequestMethod}|} {service.name}")]
                                public static partial void Started(ILogger logger, int count, string method, string service);
                            }
                            """,
            editorConfig: "dotnet_code_quality.AASL.property_naming = semantic_conventions");
    }

    [Fact]
    public Task SemanticConventions_special_placeholders_are_skipped()
    {
        return AnalyzerTestHost.VerifyAsync(
            /*lang=csharp*/ """
                            using System;
                            using Microsoft.Extensions.Logging;
                            public static partial class Log
                            {
                                [LoggerMessage(EventId = 1, Message = "{Logger} {Level} {Exception}")]
                                public static partial void Started(ILogger logger, LogLevel level, Exception exception);
                            }
                            """,
            editorConfig: "dotnet_code_quality.AASL.property_naming = semantic_conventions");
    }

    [Fact]
    public Task SemanticConventions_scoped_to_context_rule_does_not_warn_on_logger_message()
    {
        return AnalyzerTestHost.VerifyAsync(
            /*lang=csharp*/ """
                            using Microsoft.Extensions.Logging;
                            public static partial class Log
                            {
                                [LoggerMessage(EventId = 1, Level = LogLevel.Information, Message = "Call {Method}")]
                                public static partial void RequestStarted(ILogger logger, string method);
                            }
                            """,
            editorConfig: "dotnet_code_quality.AASL0010.property_naming = semantic_conventions");
    }

    [Fact]
    public Task SemanticConventions_scoped_to_template_naming_warns_on_logger_message()
    {
        return AnalyzerTestHost.VerifyAsync(
            /*lang=csharp*/ """
                            using Microsoft.Extensions.Logging;
                            public static partial class Log
                            {
                                [{|AASL0012:LoggerMessage|}(EventId = 1, Level = LogLevel.Information, Message = "Call {http.request.method}")]
                                public static partial void RequestStarted(ILogger logger, string method);
                            }
                            """,
            editorConfig: "dotnet_code_quality.AASL0009.property_naming = semantic_conventions");
    }

    [Fact]
    public Task Instance_logger_field()
    {
        return AnalyzerTestHost.VerifyAsync( /*lang=csharp*/ """
                                                             using Microsoft.Extensions.Logging;
                                                             public partial class Worker
                                                             {
                                                                 private readonly ILogger _logger;
                                                                 public Worker(ILogger logger) { _logger = logger; }

                                                                 [LoggerMessage(EventId = 1, Level = LogLevel.Information, Message = "Processing {|AASL0009:{orderId}|}")]
                                                                 public partial void ProcessingOrder(int orderId);
                                                             }
                                                             """);
    }

    [Fact]
    public Task Primary_constructor_logger()
    {
        return AnalyzerTestHost.VerifyAsync( /*lang=csharp*/ """
                                                             using Microsoft.Extensions.Logging;
                                                             public partial class Worker(ILogger logger)
                                                             {
                                                                 [LoggerMessage(EventId = 1, Level = LogLevel.Information, Message = "Processing {|AASL0009:{orderId}|}")]
                                                                 public partial void ProcessingOrder(int orderId);
                                                             }
                                                             """);
    }

    [Fact]
    public Task Dynamic_log_level_parameter()
    {
        return AnalyzerTestHost.VerifyAsync( /*lang=csharp*/ """
                                                             using Microsoft.Extensions.Logging;
                                                             public static partial class Log
                                                             {
                                                                 [LoggerMessage(EventId = 1, Message = "Processing {|AASL0009:{orderId}|}")]
                                                                 public static partial void ProcessingOrder(ILogger logger, LogLevel level, int orderId);
                                                             }
                                                             """);
    }

    [Fact]
    public Task Constructor_arguments()
    {
        return AnalyzerTestHost.VerifyAsync( /*lang=csharp*/ """
                                                             using Microsoft.Extensions.Logging;
                                                             public static partial class Log
                                                             {
                                                                 [LoggerMessage(1, LogLevel.Information, "Processing {|AASL0009:{orderId}|}")]
                                                                 public static partial void ProcessingOrder(ILogger logger, int orderId);
                                                             }
                                                             """);
    }

    [Fact]
    public Task Omitted_message_is_not_flagged()
    {
        return AnalyzerTestHost.VerifyAsync( /*lang=csharp*/ """
                                                             using Microsoft.Extensions.Logging;
                                                             public static partial class Log
                                                             {
                                                                 [LoggerMessage(EventId = 1, Level = LogLevel.Information)]
                                                                 public static partial void ProcessingOrder(ILogger logger, int orderId);
                                                             }
                                                             """);
    }

    [Fact]
    public Task Reordered_parameters_match_by_name()
    {
        return AnalyzerTestHost.VerifyAsync( /*lang=csharp*/ """
                                                             using Microsoft.Extensions.Logging;
                                                             public static partial class Log
                                                             {
                                                                 [LoggerMessage(EventId = 1, Level = LogLevel.Information, Message = "{|AASL0006:{OrderId}|} {|AASL0006:{OrderId}|}")]
                                                                 public static partial void ProcessingOrder(int orderId, ILogger logger);
                                                             }
                                                             """);
    }

    [Fact]
    public Task Case_insensitive_placeholder_is_not_a_missing_parameter()
    {
        return AnalyzerTestHost.VerifyAsync( /*lang=csharp*/ """
                                                             using Microsoft.Extensions.Logging;
                                                             public static partial class Log
                                                             {
                                                                 [LoggerMessage(EventId = 1, Level = LogLevel.Information, Message = "Processing {OrderId}")]
                                                                 public static partial void ProcessingOrder(ILogger logger, int orderId);
                                                             }
                                                             """);
    }

    [Fact]
    public Task Format_specifier_is_preserved_and_not_destructured()
    {
        return AnalyzerTestHost.VerifyAsync( /*lang=csharp*/ """
                                                             using Microsoft.Extensions.Logging;
                                                             public static partial class Log
                                                             {
                                                                 [LoggerMessage(EventId = 1, Level = LogLevel.Information, Message = "Value is {Value:E}")]
                                                                 public static partial void UsingFormatSpecifier(ILogger logger, double value);
                                                             }
                                                             """);
    }

    [Fact]
    public Task First_exception_placeholder_is_left_to_syslib()
    {
        return AnalyzerTestHost.VerifyAsync( /*lang=csharp*/ """
                                                             using System;
                                                             using Microsoft.Extensions.Logging;
                                                             public static partial class Log
                                                             {
                                                                 [LoggerMessage(EventId = 1, Level = LogLevel.Debug, Message = "M1 {Ex} {Ex2}")]
                                                                 public static partial void WarningLogMethod(ILogger logger, Exception ex, Exception ex2);
                                                             }
                                                             """);
    }

    [Fact]
    public Task Subsequent_exception_is_an_ordinary_template_parameter()
    {
        return AnalyzerTestHost.VerifyAsync( /*lang=csharp*/ """
                                                             using System;
                                                             using Microsoft.Extensions.Logging;
                                                             public static partial class Log
                                                             {
                                                                 [LoggerMessage(EventId = 110, Level = LogLevel.Debug, Message = "M1 {Ex3} {|AASL0009:{ex2}|}")]
                                                                 public static partial void ValidLogMethod(ILogger logger, Exception ex, Exception ex2, Exception ex3);
                                                             }
                                                             """);
    }

    [Fact]
    public Task Generic_method()
    {
        return AnalyzerTestHost.VerifyAsync( /*lang=csharp*/ """
                                                             using Microsoft.Extensions.Logging;
                                                             public static partial class Log
                                                             {
                                                                 [LoggerMessage(EventId = 1, Level = LogLevel.Information, Message = "Saw {|AASL0009:{value}|}{|AASL0011:.|}")]
                                                                 public static partial void Saw<T>(ILogger logger, T value);
                                                             }
                                                             """);
    }

    [Theory]
    [InlineData("Processing {|AASL0009:{order}|}", "Order order")]
    [InlineData("Processing {logger}", "ILogger<Order> logger")]
    public Task Parameters_are_classified_by_type(string message, string parameter) => AnalyzerTestHost.VerifyAsync(
        $$"""
          using Microsoft.Extensions.Logging;
          class Order { }
          partial class C
          {
              ILogger _logger;
              [LoggerMessage(1, LogLevel.Information, "{{message}}")]
              partial void Processing({{parameter}});
          }
          """);

    [Theory]
    [InlineData("using Obs = System.ObsoleteAttribute; class C { [Obs(\"{orderId}.\")] void M(int orderId) { } }")]
    [InlineData("class C { [LoggerMessage(\"{orderId}.\")] void M(int orderId) { } }")]
    public Task Other_attributes_are_ignored(string source) => AnalyzerTestHost.VerifyAsync(source);

    [Theory]
    [InlineData("LoggerMessage(Level = LogLevel.Information)", "")]
    [InlineData("LoggerMessage(Message = \"Processing {orderId})", ";")]
    [InlineData("LoggerMessage(Message = \"C:\\q {orderId}\")", ";")]
    [InlineData("LoggerMessage(Message = Unfinished)", ";")]
    public Task Unfinished_messages_are_ignored(string attribute, string end) => AnalyzerTestHost.VerifyAsync(
        $$"""
          using Microsoft.Extensions.Logging;
          partial class C
          {
              private const string Unfinished;
              [{{attribute}}]
              static partial void Processing(ILogger logger, int orderId){{end}}
          }
          """);

    [Fact]
    public Task Constant_from_another_assembly_is_checked()
    {
        var references = NuGetPackageResolver.GetReferences();
        var library = CSharpCompilation.Create("Library",
            [
                CSharpSyntaxTree.ParseText(
                    "public static class Lib { public const string Text = \"Processing {orderId}\"; }",
                    cancellationToken: TestContext.Current.CancellationToken)
            ],
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var image = new MemoryStream();
        Assert.True(library.Emit(image, cancellationToken: TestContext.Current.CancellationToken).Success);
        return AnalyzerTestHost.VerifyAsync(
            /*lang=csharp*/ """
                            using Microsoft.Extensions.Logging;
                            partial class C
                            {
                                [LoggerMessage(Message = {|AASL0009:Lib.Text|})]
                                static partial void Processing(ILogger logger, int orderId);
                            }
                            """,
            references: references
                .Add(MetadataReference.CreateFromFile(typeof(Microsoft.Extensions.Logging.ILogger).Assembly.Location))
                .Add(MetadataReference.CreateFromImage(image.ToArray())));
    }

    // The generator already reports the first exception's hole as SYSLIB1013.
    [Fact]
    public Task Generic_exception_is_special()
    {
        return AnalyzerTestHost.VerifyAsync( /*lang=csharp*/ """
                                                             using System;
                                                             using Microsoft.Extensions.Logging;
                                                             public static partial class Log
                                                             {
                                                                 [LoggerMessage(EventId = 1, Level = LogLevel.Error, Message = "Failed {ex} {|AASL0009:{ex2}|}")]
                                                                 public static partial void Failed<T>(ILogger logger, T ex, T ex2) where T : Exception;
                                                             }
                                                             """);
    }

    [Fact]
    public Task Invalid_non_partial_method_does_not_emit_exception_or_constant_rules()
    {
        return AnalyzerTestHost.VerifyAsync( /*lang=csharp*/ """
                                                             using Microsoft.Extensions.Logging;
                                                             public static class Log
                                                             {
                                                                 [LoggerMessage(EventId = 1, Level = LogLevel.Information, Message = "Processing {|AASL0009:{orderId}|}")]
                                                                 public static void ProcessingOrder(ILogger logger, int orderId) { }
                                                             }
                                                             """);
    }

    [Fact]
    public Task Complex_object_is_not_flagged_for_logger_message()
    {
        return AnalyzerTestHost.VerifyAsync( /*lang=csharp*/ """
                                                             using Microsoft.Extensions.Logging;
                                                             public sealed class Order { }
                                                             public static partial class Log
                                                             {
                                                                 [LoggerMessage(EventId = 1, Level = LogLevel.Information, Message = "Order {Order}")]
                                                                 public static partial void ProcessingOrder(ILogger logger, Order order);
                                                             }
                                                             """);
    }

    [Fact]
    public Task Anonymous_object_is_not_flagged_for_logger_message()
    {
        return AnalyzerTestHost.VerifyAsync( /*lang=csharp*/ """
                                                             using Microsoft.Extensions.Logging;
                                                             public static partial class Log
                                                             {
                                                                 [LoggerMessage(EventId = 1, Level = LogLevel.Information, Message = "Order {Order}")]
                                                                 public static partial void ProcessingOrder(ILogger logger, object order);
                                                             }
                                                             """);
    }

    [Fact]
    public Task Positional_placeholder_with_unambiguous_parameter()
    {
        return AnalyzerTestHost.VerifyAsync( /*lang=csharp*/ """
                                                             using Microsoft.Extensions.Logging;
                                                             public static partial class Log
                                                             {
                                                                 [LoggerMessage(EventId = 1, Level = LogLevel.Information, Message = "Processing {|AASL0008:{0}|}")]
                                                                 public static partial void ProcessingOrder(ILogger logger, int orderId);
                                                             }
                                                             """);
    }

    [Fact]
    public Task Constant_message_exclusive_to_method()
    {
        return AnalyzerTestHost.VerifyAsync( /*lang=csharp*/ """
                                                             using Microsoft.Extensions.Logging;
                                                             public static partial class Log
                                                             {
                                                                 const string Msg = "Processing {|AASL0009:{orderId}|}{|AASL0011:.|}";

                                                                 [LoggerMessage(EventId = 1, Level = LogLevel.Information, Message = Msg)]
                                                                 public static partial void ProcessingOrder(ILogger logger, int orderId);
                                                             }
                                                             """);
    }

    [Fact]
    public async Task Shared_constant_reports_but_is_not_rewritten()
    {
        const string source = /*lang=csharp*/ """
                                              using Microsoft.Extensions.Logging;
                                              public static partial class Log
                                              {
                                                  const string Msg = "Processing {orderId}";

                                                  [LoggerMessage(EventId = 1, Level = LogLevel.Information, Message = Msg)]
                                                  public static partial void ProcessingOrder(ILogger logger, int orderId);

                                                  [LoggerMessage(EventId = 2, Level = LogLevel.Information, Message = Msg)]
                                                  public static partial void ProcessingOrderAgain(ILogger logger, int orderId);
                                              }
                                              """;
        var diagnostics = await AnalyzerTestHost.GetDiagnosticsAsync(source);
        var naming = diagnostics.Where(d => d.Id == "AASL0009").ToList();
        Assert.NotEmpty(naming);
        Assert.All(naming, d =>
        {
            Assert.True(d.Properties.TryGetValue("AllowRewrite", out var allow));
            Assert.Equal("false", allow);
        });
    }

    [Fact]
    public async Task Public_constant_reports_but_has_no_rename_or_period_fix()
    {
        const string source = /*lang=csharp*/ """
                                              using Microsoft.Extensions.Logging;
                                              public static partial class Log
                                              {
                                                  public const string Msg = "Processing {|AASL0009:{orderId}|}{|AASL0011:.|}";

                                                  [LoggerMessage(EventId = 1, Level = LogLevel.Information, Message = Msg)]
                                                  public static partial void ProcessingOrder(ILogger logger, int orderId);
                                              }
                                              """;

        await AnalyzerTestHost.VerifyNoFixAsync(
            source,
            "AASL0009",
            typeof(RenameTemplatePropertyCodeFixProvider));
        await AnalyzerTestHost.VerifyNoFixAsync(
            source,
            "AASL0011",
            typeof(RemoveTrailingPeriodCodeFixProvider));
    }

    [Fact]
    public Task String_constructor_argument()
    {
        return AnalyzerTestHost.VerifyAsync( /*lang=csharp*/ """
                                                             using Microsoft.Extensions.Logging;
                                                             public static partial class Log
                                                             {
                                                                 [LoggerMessage("Processing {|AASL0009:{orderId}|}")]
                                                                 public static partial void ProcessingOrder(ILogger logger, LogLevel level, int orderId);
                                                             }
                                                             """);
    }

    [Fact]
    public Task CSharp10_constructor_message()
    {
        return AnalyzerTestHost.VerifyAsync(
            /*lang=csharp*/ """
                            using Microsoft.Extensions.Logging;
                            public static partial class Log
                            {
                                [LoggerMessage(1, LogLevel.Information, "Processing {|AASL0009:{orderId}|}")]
                                public static partial void ProcessingOrder(ILogger logger, int orderId);
                            }
                            """,
            languageVersion: LanguageVersion.CSharp10);
    }

    [Fact]
    public Task Named_constructor_arguments_before_positional_message()
    {
        return AnalyzerTestHost.VerifyAsync( /*lang=csharp*/ """
                                                             using Microsoft.Extensions.Logging;
                                                             public static partial class Log
                                                             {
                                                                 [LoggerMessage(eventId: 1, level: LogLevel.Information, "Processing {|AASL0009:{userId}|}{|AASL0011:.|}")]
                                                                 public static partial void ProcessingOrder(ILogger logger, int userId);
                                                             }
                                                             """);
    }

    [Fact]
    public async Task Constant_interpolated_message_reports_without_rewrite()
    {
        const string markedSource = /*lang=csharp*/ """
                                                    using Microsoft.Extensions.Logging;
                                                    public static partial class Log
                                                    {
                                                        const string Shared = "{userId}.";

                                                        [LoggerMessage(5, LogLevel.Information, {|AASL0009:$"{Shared}"|})]
                                                        public static partial void ProcessingOrder(ILogger logger, int userId);
                                                    }
                                                    """;
        var (source, expected) = Markup.Parse(markedSource);
        var expressionSpan = Assert.Single(expected).Span;
        var diagnostics = await AnalyzerTestHost.GetDiagnosticsAsync(source);
        var actual = diagnostics
            .Where(diagnostic => diagnostic.Id is "AASL0009" or "AASL0011")
            .OrderBy(diagnostic => diagnostic.Id, StringComparer.Ordinal)
            .ToList();

        Assert.Collection(
            actual,
            diagnostic => Assert.Equal("AASL0009", diagnostic.Id),
            diagnostic => Assert.Equal("AASL0011", diagnostic.Id));
        Assert.All(actual, diagnostic =>
        {
            Assert.Equal(expressionSpan, diagnostic.Location.SourceSpan);
            Assert.True(diagnostic.Properties.TryGetValue("AllowRewrite", out var allow));
            Assert.Equal("false", allow);
        });
    }

    [Fact]
    public Task Contextual_logger_still_applies_on_containing_type()
    {
        return AnalyzerTestHost.VerifyAsync( /*lang=csharp*/ """
                                                             using Microsoft.Extensions.Logging;
                                                             public partial class Worker
                                                             {
                                                                 public Worker({|AASL0004:ILogger<Other>|} log) { }

                                                                 [LoggerMessage(EventId = 1, Level = LogLevel.Information, Message = "Go")]
                                                                 public partial void Go();
                                                             }
                                                             public sealed class Other { }
                                                             """);
    }

    [Fact]
    public Task Generated_implementation_does_not_suppress_or_duplicate_attribute_diagnostics()
    {
        const string generated = /*lang=csharp*/ """
                                                 using Microsoft.Extensions.Logging;

                                                 // <auto-generated/>
                                                 #nullable enable
                                                 partial class Log
                                                 {
                                                     [System.CodeDom.Compiler.GeneratedCodeAttribute("Microsoft.Extensions.Logging.Generators", "8.0.10.46610")]
                                                     private static readonly System.Action<ILogger, int, System.Exception?> __ProcessingOrderCallback =
                                                         LoggerMessage.Define<int>(LogLevel.Information, new EventId(1, nameof(ProcessingOrder)), "Processing {orderId}.", new LogDefineOptions { SkipEnabledCheck = true });

                                                     [System.CodeDom.Compiler.GeneratedCodeAttribute("Microsoft.Extensions.Logging.Generators", "8.0.10.46610")]
                                                     public static partial void ProcessingOrder(ILogger logger, int orderId)
                                                     {
                                                         __ProcessingOrderCallback(logger, orderId, null);
                                                     }
                                                 }
                                                 """;

        return AnalyzerTestHost.VerifyAsync(
            /*lang=csharp*/ """
                            using Microsoft.Extensions.Logging;
                            public static partial class Log
                            {
                                [LoggerMessage(EventId = 1, Level = LogLevel.Information, Message = "Processing {|AASL0009:{orderId}|}{|AASL0011:.|}")]
                                public static partial void ProcessingOrder(ILogger logger, int orderId);
                            }
                            """,
            additionalSources: new[]
            {
                ("Microsoft.Extensions.Logging.Generators/LoggerMessage.g.cs", generated)
            });
    }

    [Fact]
    public async Task Cross_tree_constant_interpolated_message_is_analyzed_without_throwing()
    {
        const string messages = /*lang=csharp*/ """
                                                public static partial class Log
                                                {
                                                    private const string Msg = $"Processing {{orderId}}.";
                                                }
                                                """;
        const string loggingMethod = /*lang=csharp*/ """
                                                     using Microsoft.Extensions.Logging;
                                                     public static partial class Log
                                                     {
                                                         [LoggerMessage(EventId = 1, Level = LogLevel.Information, Message = Msg)]
                                                         public static partial void ProcessingOrder(ILogger logger, int orderId);
                                                     }
                                                     """;

        var outcome = await AnalyzerTestHost.AnalyzeAsync(
            loggingMethod,
            additionalSources: new[] { ("/0/Log.Messages.cs", messages) },
            cancellationToken: TestContext.Current.CancellationToken);
        var diagnostics = outcome.Diagnostics.Where(d => d.Id.StartsWith("AASL", StringComparison.Ordinal)).ToList();

        Assert.Collection(
            diagnostics.OrderBy(d => d.Id, StringComparer.Ordinal),
            diagnostic => Assert.Equal("AASL0009", diagnostic.Id),
            diagnostic => Assert.Equal("AASL0011", diagnostic.Id));
    }

    [Fact]
    public async Task Cross_tree_constant_reports_on_attribute_reference_without_fix()
    {
        const string messages = /*lang=csharp*/ """
                                                public static partial class Log
                                                {
                                                    private const string Msg = "Processing {orderId}.";
                                                }
                                                """;
        const string markedLoggingMethod = /*lang=csharp*/ """
                                                           using Microsoft.Extensions.Logging;
                                                           public static partial class Log
                                                           {
                                                               [LoggerMessage(EventId = 1, Level = LogLevel.Information, Message = {|AASL0009:Msg|})]
                                                               public static partial void ProcessingOrder(ILogger logger, int orderId);
                                                           }
                                                           """;
        var (loggingMethod, expected) = Markup.Parse(markedLoggingMethod);
        var expectedSpan = Assert.Single(expected).Span;
        var additionalSources = new[] { ("/0/Log.Messages.cs", messages) };

        var diagnostics = await AnalyzerTestHost.GetWorkspaceDiagnosticsAsync(
            loggingMethod,
            editorConfig: "",
            sourcePath: "/0/Log.cs",
            additionalSources: additionalSources);
        var naming = Assert.Single(diagnostics.Where(diagnostic => diagnostic.Id == "AASL0009"));
        Assert.Equal("/0/Log.cs", naming.Location.SourceTree?.FilePath);
        Assert.Equal(expectedSpan, naming.Location.SourceSpan);
        Assert.Equal("false", naming.Properties["AllowRewrite"]);

        await AnalyzerTestHost.VerifyNoFixAsync(
            markedLoggingMethod,
            "AASL0009",
            typeof(RenameTemplatePropertyCodeFixProvider),
            sourcePath: "/0/Log.cs",
            additionalSources: additionalSources);
    }

    [Fact]
    public Task Same_file_generated_implementation_is_not_double_reported()
    {
        return AnalyzerTestHost.VerifyAsync( /*lang=csharp*/ """
                                                             using Microsoft.Extensions.Logging;
                                                             public static partial class Log
                                                             {
                                                                 [LoggerMessage(EventId = 1, Level = LogLevel.Information, Message = "Processing {|AASL0009:{orderId}|}")]
                                                                 public static partial void ProcessingOrder(ILogger logger, int orderId);

                                                                 [System.CodeDom.Compiler.GeneratedCodeAttribute("Microsoft.Extensions.Logging.Generators", "8.0.0")]
                                                                 public static partial void ProcessingOrder(ILogger logger, int orderId) { }
                                                             }
                                                             """);
    }

    [Fact]
    public Task Unused_parameter_is_left_to_syslib()
    {
        return AnalyzerTestHost.VerifyAsync( /*lang=csharp*/ """
                                                             using Microsoft.Extensions.Logging;
                                                             public static partial class Log
                                                             {
                                                                 [LoggerMessage(EventId = 1, Level = LogLevel.Information, Message = "Hello")]
                                                                 public static partial void Hello(ILogger logger, int unused);
                                                             }
                                                             """);
    }

    [Fact]
    public Task Case_only_duplicate_is_left_to_syslib()
    {
        return AnalyzerTestHost.VerifyAsync( /*lang=csharp*/ """
                                                             using Microsoft.Extensions.Logging;
                                                             public static partial class Log
                                                             {
                                                                 [LoggerMessage(EventId = 1, Level = LogLevel.Information, Message = "{OrderId} {|AASL0009:{orderId}|}")]
                                                                 public static partial void ProcessingOrder(ILogger logger, int orderId);
                                                             }
                                                             """);
    }

    [Fact]
    public Task Level_and_message_constructor()
    {
        return AnalyzerTestHost.VerifyAsync( /*lang=csharp*/ """
                                                             using Microsoft.Extensions.Logging;
                                                             public static partial class Log
                                                             {
                                                                 [LoggerMessage(LogLevel.Information, "Processing {|AASL0009:{orderId}|}")]
                                                                 public static partial void ProcessingOrder(ILogger logger, int orderId);
                                                             }
                                                             """);
    }

    [Fact]
    public async Task Shared_constant_trailing_period_is_not_rewritten()
    {
        const string source = /*lang=csharp*/ """
                                              using Microsoft.Extensions.Logging;
                                              public static partial class Log
                                              {
                                                  const string Msg = "Processing {OrderId}.";

                                                  [LoggerMessage(EventId = 1, Level = LogLevel.Information, Message = Msg)]
                                                  public static partial void ProcessingOrder(ILogger logger, int orderId);

                                                  [LoggerMessage(EventId = 2, Level = LogLevel.Information, Message = Msg)]
                                                  public static partial void ProcessingOrderAgain(ILogger logger, int orderId);
                                              }
                                              """;
        var diagnostics = await AnalyzerTestHost.GetDiagnosticsAsync(source);
        var periods = diagnostics.Where(d => d.Id == "AASL0011").ToList();
        Assert.NotEmpty(periods);
        Assert.All(periods, d =>
        {
            Assert.True(d.Properties.TryGetValue("AllowRewrite", out var allow));
            Assert.Equal("false", allow);
        });
    }
}

public sealed class LoggerMessageDefineTests
{
    [Fact]
    public Task Define_applies_style_rules_without_destructuring()
    {
        return AnalyzerTestHost.VerifyAsync( /*lang=csharp*/ """
                                                             using Microsoft.Extensions.Logging;
                                                             public sealed class Order { }
                                                             public static class C
                                                             {
                                                                 private static readonly System.Action<ILogger, Order, System.Exception?> s_log =
                                                                     LoggerMessage.Define<Order>(LogLevel.Information, new EventId(1), "Order {|AASL0009:{order}|}{|AASL0011:.|}");
                                                             }
                                                             """);
    }

    [Fact]
    public Task SemanticConventions_does_not_warn_on_define()
    {
        return AnalyzerTestHost.VerifyAsync(
            /*lang=csharp*/ """
                            using Microsoft.Extensions.Logging;
                            public static class C
                            {
                                private static readonly System.Action<ILogger, string, System.Exception?> s_log =
                                    LoggerMessage.Define<string>(LogLevel.Information, new EventId(1), "Call {http.request.method}");
                            }
                            """,
            editorConfig: "dotnet_code_quality.AASL.property_naming = semantic_conventions");
    }

    [Fact]
    public Task SemanticConventions_does_not_warn_on_define_scope()
    {
        return AnalyzerTestHost.VerifyAsync(
            /*lang=csharp*/ """
                            using Microsoft.Extensions.Logging;
                            public static class C
                            {
                                private static readonly System.Func<ILogger, string, System.IDisposable?> s_scope =
                                    LoggerMessage.DefineScope<string>("Starting {http.request.method}");
                            }
                            """,
            editorConfig: "dotnet_code_quality.AASL.property_naming = semantic_conventions");
    }

    [Fact]
    public Task SemanticConventions_does_not_warn_on_define_when_template_is_not_constant()
    {
        return AnalyzerTestHost.VerifyAsync(
            /*lang=csharp*/ """
                            using Microsoft.Extensions.Logging;
                            public static class C
                            {
                                static string Format() => "Hi {Name}";
                                static void M()
                                {
                                    _ = LoggerMessage.Define(LogLevel.Information, new EventId(1), {|AASL0007:Format()|});
                                }
                            }
                            """,
            editorConfig: "dotnet_code_quality.AASL.property_naming = semantic_conventions");
    }

    [Fact]
    public Task DefineScope_applies_naming()
    {
        return AnalyzerTestHost.VerifyAsync( /*lang=csharp*/ """
                                                             using Microsoft.Extensions.Logging;
                                                             public static class C
                                                             {
                                                                 private static readonly System.Func<ILogger, string, System.IDisposable?> s_scope =
                                                                     LoggerMessage.DefineScope<string>("Starting {|AASL0009:{name}|}");
                                                             }
                                                             """);
    }

    [Fact]
    public Task Define_non_constant_template()
    {
        return AnalyzerTestHost.VerifyAsync( /*lang=csharp*/ """
                                                             using Microsoft.Extensions.Logging;
                                                             public static class C
                                                             {
                                                                 static string Format() => "Hi {Name}";
                                                                 static void M()
                                                                 {
                                                                     _ = LoggerMessage.Define(LogLevel.Information, new EventId(1), {|AASL0007:Format()|});
                                                                 }
                                                             }
                                                             """);
    }

    [Fact]
    public Task Global_using_alias_for_logger_message_attribute_is_analyzed()
    {
        return AnalyzerTestHost.VerifyAsync(
            /*lang=csharp*/ """
                            using Microsoft.Extensions.Logging;
                            public static partial class LogMessages
                            {
                                [Log(EventId = 1, Level = LogLevel.Information, Message = "Processing {|AASL0009:{orderId}|}{|AASL0011:.|}")]
                                public static partial void ProcessingOrder(ILogger logger, int orderId);
                            }
                            """,
            additionalSources:
            [
                (
                    "/0/GlobalUsings.cs",
                    "global using LogAttribute = Microsoft.Extensions.Logging.LoggerMessageAttribute;"
                )
            ],
            requireSuccessfulCompilation: true);
    }

    [Fact]
    public async Task Array_typed_message_attribute_arguments_do_not_throw()
    {
        const string source = /*lang=csharp*/ """
                                              using System;
                                              namespace Microsoft.Extensions.Logging
                                              {
                                                  public interface ILogger { }

                                                  [AttributeUsage(AttributeTargets.Method)]
                                                  public sealed class LoggerMessageAttribute : Attribute
                                                  {
                                                      public LoggerMessageAttribute() { }
                                                      public LoggerMessageAttribute(params string[] message) { }
                                                      public string[]? Message { get; set; }
                                                  }
                                              }

                                              public static class CustomLog
                                              {
                                                  [Microsoft.Extensions.Logging.LoggerMessage(Message = new[] { "abc" })]
                                                  public static void NamedArray(Microsoft.Extensions.Logging.ILogger logger) { }

                                                  [Microsoft.Extensions.Logging.LoggerMessage("abc", "def")]
                                                  public static void ParamsArray(Microsoft.Extensions.Logging.ILogger logger) { }
                                              }
                                              """;

        var outcome = await AnalyzerTestHost.AnalyzeAsync(
            source,
            references: NuGetPackageResolver.GetReferences(),
            cancellationToken: TestContext.Current.CancellationToken);
        Assert.Empty(outcome.Diagnostics.Where(d => d.Id.StartsWith("AASL", StringComparison.Ordinal)));
    }
}
