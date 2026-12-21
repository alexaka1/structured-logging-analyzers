using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Alexaka1.Analyzers.StructuredLogging.Recognition;

internal readonly struct LoggerMessageTemplate
{
    public LoggerMessageTemplate(AttributeSyntax attribute, ExpressionSyntax? expression)
    {
        Attribute = attribute;
        Expression = expression;
    }

    public AttributeSyntax Attribute { get; }

    public ExpressionSyntax? Expression { get; }
}

internal static class LoggerMessageAttributeReader
{
    public static bool TryGet(
        IMethodSymbol method,
        KnownSymbols known,
        CancellationToken cancellationToken,
        out LoggerMessageTemplate template)
    {
        template = default;
        foreach (var attribute in method.GetAttributes())
        {
            if (!LoggerMessageParameterMapper.IsLoggerMessageAttribute(attribute.AttributeClass, known))
            {
                continue;
            }

            var syntax = attribute.ApplicationSyntaxReference?.GetSyntax(cancellationToken) as AttributeSyntax;
            if (syntax is null)
            {
                continue;
            }

            var expression = FindMessageExpression(attribute, syntax);
            template = new LoggerMessageTemplate(syntax, expression);
            return true;
        }

        return false;
    }

    public static bool TryFindAttributeForDeclaration(
        IMethodSymbol method,
        MethodDeclarationSyntax methodDecl,
        KnownSymbols known,
        out AttributeData attributeData)
    {
        foreach (var attribute in method.GetAttributes())
        {
            if (!LoggerMessageParameterMapper.IsLoggerMessageAttribute(attribute.AttributeClass, known))
            {
                continue;
            }

            var syntaxRef = attribute.ApplicationSyntaxReference;
            if (syntaxRef is null)
            {
                continue;
            }

            if (syntaxRef.SyntaxTree != methodDecl.SyntaxTree ||
                !methodDecl.Span.Contains(syntaxRef.Span.Start))
            {
                attributeData = null!;
                return false;
            }

            attributeData = attribute;
            return true;
        }

        attributeData = null!;
        return false;
    }

    public static bool TryReadConstantMessage(AttributeData attribute, out string? message)
    {
        foreach (var named in attribute.NamedArguments)
        {
            if (named.Key == "Message")
            {
                message = named.Value.Value as string;
                return true;
            }
        }

        var ctor = attribute.AttributeConstructor;
        if (ctor is null)
        {
            message = null;
            return false;
        }

        var parameters = ctor.Parameters;
        for (var i = 0; i < parameters.Length; i++)
        {
            if (string.Equals(parameters[i].Name, "message", StringComparison.OrdinalIgnoreCase))
            {
                message = i < attribute.ConstructorArguments.Length
                    ? attribute.ConstructorArguments[i].Value as string
                    : null;
                return true;
            }
        }

        message = null;
        return true;
    }

    public static bool TryCreateTemplate(
        AttributeData attribute,
        CancellationToken cancellationToken,
        out LoggerMessageTemplate template)
    {
        if (attribute.ApplicationSyntaxReference?.GetSyntax(cancellationToken) is not AttributeSyntax syntax)
        {
            template = default;
            return false;
        }

        template = new LoggerMessageTemplate(syntax, FindMessageExpression(attribute, syntax));
        return true;
    }

    private static ExpressionSyntax? FindMessageExpression(AttributeData data, AttributeSyntax syntax)
    {
        if (syntax.ArgumentList is null)
        {
            return null;
        }

        var arguments = syntax.ArgumentList.Arguments;
        foreach (var argument in arguments)
        {
            if (argument.NameEquals?.Name.Identifier.ValueText == "Message")
            {
                return argument.Expression;
            }
        }

        var ctor = data.AttributeConstructor;
        if (ctor is null)
        {
            return InferLastStringArgument(arguments);
        }

        var messageIndex = -1;
        for (var i = 0; i < ctor.Parameters.Length; i++)
        {
            if (string.Equals(ctor.Parameters[i].Name, "message", StringComparison.OrdinalIgnoreCase))
            {
                messageIndex = i;
                break;
            }
        }

        if (messageIndex < 0)
        {
            return null;
        }

        foreach (var argument in arguments)
        {
            if (argument.NameEquals is not null)
            {
                continue;
            }

            var colon = argument.NameColon?.Name.Identifier.ValueText;
            if (colon is "message" or "Message")
            {
                return argument.Expression;
            }
        }

        var positional = 0;
        foreach (var argument in arguments)
        {
            if (argument.NameEquals is not null)
            {
                continue;
            }

            if (argument.NameColon is not null)
            {
                var name = argument.NameColon.Name.Identifier.ValueText;
                for (var i = 0; i < ctor.Parameters.Length; i++)
                {
                    if (ctor.Parameters[i].Name == name && positional <= i)
                    {
                        positional = i + 1;
                        break;
                    }
                }

                continue;
            }

            if (positional == messageIndex)
            {
                return argument.Expression;
            }

            positional++;
        }

        return null;
    }

    private static ExpressionSyntax? InferLastStringArgument(SeparatedSyntaxList<AttributeArgumentSyntax> arguments)
    {
        ExpressionSyntax? last = null;
        foreach (var argument in arguments)
        {
            if (argument.NameEquals is not null)
            {
                continue;
            }

            last = argument.Expression;
        }

        return last;
    }
}
