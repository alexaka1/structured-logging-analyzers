using Alexaka1.Analyzers.StructuredLogging.Tests.Infrastructure;

using Xunit;

namespace Alexaka1.Analyzers.StructuredLogging.Tests.Rules;

public sealed class ExceptionAnalyzerTests
{
    [Fact]
    public Task Exception_as_template_argument()
    {
        return AnalyzerTestHost.VerifyAsync( /*lang=csharp*/ """
                                                             using System;
                                                             using Serilog;
                                                             public static class Program
                                                             {
                                                                 public static void Main()
                                                                 {
                                                                     Log.Logger.Information("{One} {Exc}", 1, {|AASL0005:new Exception()|});
                                                                 }
                                                             }
                                                             """);
    }

    [Fact]
    public Task Exception_before_template_is_valid()
    {
        return AnalyzerTestHost.VerifyAsync( /*lang=csharp*/ """
                                                             using System;
                                                             using Serilog;
                                                             public static class Program
                                                             {
                                                                 public static void Main()
                                                                 {
                                                                     Log.Logger.Information(new Exception(), "{One}", 1);
                                                                 }
                                                             }
                                                             """);
    }

    [Fact]
    public Task Microsoft_exception_as_first_template_argument()
    {
        return AnalyzerTestHost.VerifyAsync( /*lang=csharp*/ """
                                                             using System;
                                                             using Microsoft.Extensions.Logging;
                                                             public static class Program
                                                             {
                                                                 public static void Main(ILogger logger, Exception ex)
                                                                 {
                                                                     logger.LogError("Failed {Error}", {|AASL0005:ex|});
                                                                 }
                                                             }
                                                             """);
    }

    [Fact]
    public Task Microsoft_explicit_static_extension_call_keeps_receiver_argument()
    {
        return AnalyzerTestHost.VerifyAsync( /*lang=csharp*/ """
                                                             using System;
                                                             using Microsoft.Extensions.Logging;
                                                             public static class Program
                                                             {
                                                                 public static void Main(ILogger logger, Exception ex)
                                                                 {
                                                                     LoggerExtensions.LogError(logger, "Failed {Error}", {|AASL0005:ex|});
                                                                 }
                                                             }
                                                             """);
    }

    [Fact]
    public Task Exception_before_template_still_reports_later_template_exception()
    {
        return AnalyzerTestHost.VerifyAsync( /*lang=csharp*/ """
                                                             using System;
                                                             using Serilog;
                                                             public static class Program
                                                             {
                                                                 public static void Main()
                                                                 {
                                                                     var ex = new Exception();
                                                                     var otherEx = new Exception();
                                                                     Log.Logger.Information(ex, "{One} {OtherException}", 1, {|AASL0005:otherEx|});
                                                                 }
                                                             }
                                                             """);
    }

    [Fact]
    public Task Exception_before_template_still_reports_later_inline_exception()
    {
        return AnalyzerTestHost.VerifyAsync( /*lang=csharp*/ """
                                                             using System;
                                                             using Serilog;
                                                             public static class Program
                                                             {
                                                                 public static void Main()
                                                                 {
                                                                     Log.Logger.Information(new Exception(), "{One} {OtherException}", 1, {|AASL0005:new Exception()|});
                                                                 }
                                                             }
                                                             """);
    }

    [Fact]
    public Task Named_template_before_exception_slot_is_valid()
    {
        return AnalyzerTestHost.VerifyAsync( /*lang=csharp*/ """
                                                             using System;
                                                             using Serilog;
                                                             public static class Program
                                                             {
                                                                 public static void Main()
                                                                 {
                                                                     var ex = new Exception();
                                                                     Log.Logger.Information(messageTemplate: "{One}", exception: ex);
                                                                 }
                                                             }
                                                             """);
    }

    [Fact]
    public Task Named_exception_slot_still_reports_later_template_exception()
    {
        return AnalyzerTestHost.VerifyAsync( /*lang=csharp*/ """
                                                             using System;
                                                             using Serilog;
                                                             public static class Program
                                                             {
                                                                 public static void Main()
                                                                 {
                                                                     var ex = new Exception();
                                                                     var otherEx = new InvalidOperationException();
                                                                     Log.Logger.Information(exception: ex, messageTemplate: "{One} {OtherException}", 1, {|AASL0005:otherEx|});
                                                                 }
                                                             }
                                                             """);
    }

    [Fact]
    public Task Dynamic_template_still_reports_exception()
    {
        return AnalyzerTestHost.VerifyAsync( /*lang=csharp*/ """
                                                             using System;
                                                             using Serilog;
                                                             public static class Program
                                                             {
                                                                 public static void Main()
                                                                 {
                                                                     Log.Logger.Information({|AASL0007:$"{DateTime.Now} {{Error}}"|}, {|AASL0005:new Exception()|});
                                                                 }
                                                             }
                                                             """);
    }

    [Fact]
    public Task Named_arguments_use_parameter_binding_for_exception_placement()
    {
        return AnalyzerTestHost.VerifyAsync( /*lang=csharp*/ """
                                                             using System;
                                                             using Microsoft.Extensions.Logging;
                                                             using Serilog;
                                                             class C
                                                             {
                                                                 void M(Microsoft.Extensions.Logging.ILogger logger, Exception ex, object a)
                                                                 {
                                                                     Log.Error(messageTemplate: "x {A}", exception: ex, propertyValue: a);
                                                                     Log.Error(messageTemplate: "x", exception: ex);
                                                                     logger.LogError(message: "x {A}", args: a, exception: ex);
                                                                     Log.Error(propertyValue: {|AASL0005:ex|}, messageTemplate: "{P}");
                                                                 }
                                                             }
                                                             """);
    }

    [Fact]
    public Task Constrained_exception_type_parameter_is_invalid_template_argument()
    {
        return AnalyzerTestHost.VerifyAsync( /*lang=csharp*/ """
                                                             using System;
                                                             using Serilog;
                                                             class C<TEx> where TEx : Exception
                                                             {
                                                                 void M(TEx tex)
                                                                 {
                                                                     Log.Error("x {E} {F}", 1, {|AASL0005:tex|});
                                                                 }
                                                             }
                                                             """);
    }

    [Fact]
    public Task Target_typed_default_exception_is_reported()
    {
        return AnalyzerTestHost.VerifyAsync( /*lang=csharp*/ """
                                                             using System;
                                                             using Serilog;
                                                             class C
                                                             {
                                                                 void M()
                                                                 {
                                                                     Log.Error<Exception>("{Ex}", {|AASL0005:default|});
                                                                     Log.Error<Exception>("{Ex}", {|AASL0005:default(Exception)|});
                                                                 }
                                                             }
                                                             """,
            requireSuccessfulCompilation: true);
    }

    [Fact]
    public Task Wrapped_fixed_arguments_match_across_positional_and_operation_paths()
    {
        return AnalyzerTestHost.VerifyAsync( /*lang=csharp*/ """
                                                             #nullable enable
                                                             using System;
                                                             using Microsoft.Extensions.Logging;
                                                             using Serilog;
                                                             class C
                                                             {
                                                                 void M(Serilog.ILogger slog, Microsoft.Extensions.Logging.ILogger logger, Exception? ex)
                                                                 {
                                                                     slog.Error("{A}", {|AASL0005:ex!|});
                                                                     slog.Error(propertyValue: {|AASL0005:ex!|}, messageTemplate: "{A}");
                                                                     logger.LogError(("{A} {B}{|AASL0011:.|}"), 1, {|AASL0005:ex|});
                                                                     logger.LogError(("{A}{|AASL0011:.|}"), {|AASL0005:ex|});
                                                                 }
                                                             }
                                                             """,
            requireSuccessfulCompilation: true);
    }
}
