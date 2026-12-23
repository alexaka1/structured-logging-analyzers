using System.Globalization;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Alexaka1.Analyzers.StructuredLogging.CodeFixes;

[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(ReplaceContextualLoggerTypeCodeFixProvider))]
[Shared]
public sealed class ReplaceContextualLoggerTypeCodeFixProvider : CodeFixProvider
{
    public override ImmutableArray<string> FixableDiagnosticIds =>
        ImmutableArray.Create(DiagnosticIds.ContextualLoggerMismatch);

    public override FixAllProvider GetFixAllProvider() => WellKnownFixAllProviders.BatchFixer;

    public override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        var root = await context.Document.GetSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);
        var model = await context.Document.GetSemanticModelAsync(context.CancellationToken).ConfigureAwait(false);
        if (root is null || model is null)
        {
            return;
        }

        List<string>? errors = null;
        foreach (var diagnostic in context.Diagnostics)
        {
            if (!TryGetReplacement(root, model, diagnostic.Location.SourceSpan, context.CancellationToken, out _,
                    out var containingName))
            {
                continue;
            }

            // Other uses of the logger, such as passing it on or a field in another part, can need the old type.
            var updated = await ApplyAsync(context.Document, diagnostic, context.CancellationToken)
                .ConfigureAwait(false);
            var updatedModel = await updated.GetSemanticModelAsync(context.CancellationToken).ConfigureAwait(false);
            errors ??= GetErrors(model, context.CancellationToken);
            if (updatedModel is null || HasNewError(errors, GetErrors(updatedModel, context.CancellationToken)))
            {
                continue;
            }

            context.RegisterCodeFix(
                CodeAction.Create(
                    $"Use {containingName} as the logger category",
                    ct => ApplyAsync(context.Document, diagnostic, ct),
                    nameof(ReplaceContextualLoggerTypeCodeFixProvider)),
                diagnostic);
        }
    }

    private static List<string> GetErrors(SemanticModel model, CancellationToken cancellationToken)
    {
        var errors = new List<string>();
        foreach (var diagnostic in model.GetDiagnostics(cancellationToken: cancellationToken))
        {
            if (diagnostic.Severity == DiagnosticSeverity.Error)
            {
                errors.Add(diagnostic.Id + diagnostic.GetMessage(CultureInfo.InvariantCulture));
            }
        }

        return errors;
    }

    // The fix can remove one error and add another, so the number alone says little.
    private static bool HasNewError(List<string> before, List<string> after)
    {
        var remaining = new List<string>(before);
        return after.Exists(error => !remaining.Remove(error));
    }

    private static async Task<Document> ApplyAsync(
        Document document,
        Diagnostic diagnostic,
        CancellationToken cancellationToken)
    {
        var root = await document.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false);
        var model = await document.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false);
        if (root is null || model is null)
        {
            return document;
        }

        if (!TryGetReplacement(
                root,
                model,
                diagnostic.Location.SourceSpan,
                cancellationToken,
                out var replacements,
                out _))
        {
            return document;
        }

        var updated = root.ReplaceNodes(replacements.Keys, (original, _) => replacements[original]);
        return document.WithSyntaxRoot(updated);
    }

    private static bool TryGetReplacement(
        SyntaxNode root,
        SemanticModel model,
        Microsoft.CodeAnalysis.Text.TextSpan span,
        CancellationToken cancellationToken,
        out Dictionary<TypeSyntax, TypeSyntax> replacements,
        out string containingName)
    {
        replacements = new Dictionary<TypeSyntax, TypeSyntax>();
        containingName = string.Empty;

        var node = root.FindNode(span, getInnermostNodeForTie: true);
        var containingType = node.FirstAncestorOrSelf<TypeDeclarationSyntax>();
        if (containingType is null)
        {
            return false;
        }

        if (model.GetDeclaredSymbol(containingType, cancellationToken) is not { } containingNamed)
        {
            return false;
        }

        containingName = containingNamed.ToMinimalDisplayString(model, span.Start);
        if (string.IsNullOrEmpty(containingName))
        {
            return false;
        }

        var invocation = node as InvocationExpressionSyntax ?? node.FirstAncestorOrSelf<InvocationExpressionSyntax>();
        if (invocation is not null &&
            span.Start >= invocation.SpanStart &&
            span.End <= invocation.Span.End &&
            IsForContextInvocation(invocation))
        {
            var typeArgument = GetSingleTypeArgument(invocation);
            if (typeArgument is null)
            {
                return false;
            }

            replacements[typeArgument] = ParseType(containingName, typeArgument);
            return true;
        }

        var reportedType = node as TypeSyntax ?? node.FirstAncestorOrSelf<TypeSyntax>();
        if (reportedType is null ||
            !TryGetLoggerCategory(model, reportedType, cancellationToken, out var wrongCategory))
        {
            return false;
        }

        foreach (var typeSyntax in LoggerCategoryTypes(containingType, HasOwnLogger))
        {
            if (!TryGetLoggerCategory(model, typeSyntax, cancellationToken, out var category) ||
                !SymbolEqualityComparer.Default.Equals(category, wrongCategory))
            {
                continue;
            }

            var argument = GetLoggerTypeArgument(typeSyntax);
            if (argument is null)
            {
                continue;
            }

            replacements[argument] = ParseType(containingName, argument);
        }

        return replacements.Count > 0;

        // Next to the type's own logger, other loggers are there to be passed on and stay as they are.
        bool HasOwnLogger(ParameterListSyntax parameters) => parameters.Parameters.Any(parameter =>
            parameter.Type is not null &&
            TryGetLoggerCategory(model, parameter.Type, cancellationToken, out var own) &&
            SymbolEqualityComparer.Default.Equals(own.OriginalDefinition, containingNamed));
    }

    private static IEnumerable<TypeSyntax> LoggerCategoryTypes(
        TypeDeclarationSyntax containingType,
        Func<ParameterListSyntax, bool> hasOwnLogger)
    {
        if (containingType.ParameterList is not null && !hasOwnLogger(containingType.ParameterList))
        {
            foreach (var parameter in containingType.ParameterList.Parameters)
            {
                if (parameter.Type is not null)
                {
                    yield return parameter.Type;
                }
            }
        }

        foreach (var member in containingType.Members)
        {
            if (member is TypeDeclarationSyntax)
            {
                continue;
            }

            switch (member)
            {
                case ConstructorDeclarationSyntax constructor when !hasOwnLogger(constructor.ParameterList):
                    foreach (var parameter in constructor.ParameterList.Parameters)
                    {
                        if (parameter.Type is not null)
                        {
                            yield return parameter.Type;
                        }
                    }

                    break;
                case FieldDeclarationSyntax field:
                    yield return field.Declaration.Type;
                    break;
                case PropertyDeclarationSyntax property:
                    yield return property.Type;
                    break;
            }
        }
    }

    private static bool IsForContextInvocation(InvocationExpressionSyntax invocation)
    {
        var name = invocation.Expression switch
        {
            GenericNameSyntax generic => generic.Identifier.ValueText,
            MemberAccessExpressionSyntax { Name: GenericNameSyntax genericName } => genericName.Identifier.ValueText,
            _ => null
        };
        return name == "ForContext";
    }

    private static TypeSyntax? GetSingleTypeArgument(InvocationExpressionSyntax invocation)
    {
        var typeArguments = invocation.Expression switch
        {
            GenericNameSyntax generic => generic.TypeArgumentList,
            MemberAccessExpressionSyntax { Name: GenericNameSyntax genericName } => genericName.TypeArgumentList,
            _ => null
        };
        return typeArguments is { Arguments.Count: 1 } ? typeArguments.Arguments[0] : null;
    }

    private static bool TryGetLoggerCategory(
        SemanticModel model,
        TypeSyntax type,
        CancellationToken cancellationToken,
        out ITypeSymbol category)
    {
        category = null!;
        var symbol = model.GetTypeInfo(UnwrapNullable(type), cancellationToken).Type as INamedTypeSymbol;
        if (symbol is null || symbol.TypeArguments.Length != 1)
        {
            return false;
        }

        if (symbol.OriginalDefinition.MetadataName != "ILogger`1" ||
            symbol.ContainingNamespace?.ToDisplayString() != "Microsoft.Extensions.Logging")
        {
            return false;
        }

        category = symbol.TypeArguments[0];
        return true;
    }

    private static TypeSyntax? GetLoggerTypeArgument(TypeSyntax type)
    {
        var current = UnwrapNullable(type);
        while (current is QualifiedNameSyntax qualified)
        {
            current = qualified.Right;
        }

        if (current is AliasQualifiedNameSyntax alias)
        {
            current = alias.Name;
        }

        return current is GenericNameSyntax { TypeArgumentList.Arguments.Count: 1 } generic
            ? generic.TypeArgumentList.Arguments[0]
            : null;
    }

    private static TypeSyntax UnwrapNullable(TypeSyntax type) =>
        type is NullableTypeSyntax nullable ? nullable.ElementType : type;

    private static TypeSyntax ParseType(string display, TypeSyntax original) =>
        SyntaxFactory.ParseTypeName(display).WithTriviaFrom(original);
}
