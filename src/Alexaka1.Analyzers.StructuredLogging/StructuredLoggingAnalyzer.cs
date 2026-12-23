using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

using Alexaka1.Analyzers.StructuredLogging.Classification;
using Alexaka1.Analyzers.StructuredLogging.Configuration;
using Alexaka1.Analyzers.StructuredLogging.Mapping;
using Alexaka1.Analyzers.StructuredLogging.Parsing;
using Alexaka1.Analyzers.StructuredLogging.Recognition;

namespace Alexaka1.Analyzers.StructuredLogging;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class StructuredLoggingAnalyzer : DiagnosticAnalyzer
{
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => Descriptors.All;

    public override void Initialize(AnalysisContext context)
    {
        context.EnableConcurrentExecution();
        // Analyze user partials whose implementation is generated ([LoggerMessage]).
        // Skip generated trees ourselves so copied Define strings are not double-reported.
        context.ConfigureGeneratedCodeAnalysis(
            GeneratedCodeAnalysisFlags.Analyze | GeneratedCodeAnalysisFlags.ReportDiagnostics);
        context.RegisterCompilationStartAction(OnCompilationStart);
    }

    private static void OnCompilationStart(CompilationStartAnalysisContext context)
    {
        var known = KnownSymbols.Resolve(context.Compilation, context.CancellationToken);
        if (!known.HasAnyLoggingLibrary && !known.HasGenericMicrosoftLogger)
        {
            return;
        }

        var classifier = new LoggingInvocationClassifier(known);
        var regexCache = new RegexCache();
        var settingsCache = new ConcurrentDictionary<SyntaxTree, AnalyzerSettings>();
        var generatedTrees = new ConcurrentDictionary<SyntaxTree, bool>();
        var analyzerOptions = context.Options;
        var generatedTreeDetector =
            new Func<SyntaxTree, bool>(tree => GeneratedCode.IsGenerated(tree, analyzerOptions));
        var constTemplateExclusivity = new ConcurrentDictionary<ISymbol, bool>(SymbolEqualityComparer.Default);
        var identifierTokensByType = new ConcurrentDictionary<INamedTypeSymbol,
            ImmutableDictionary<string, ImmutableArray<SyntaxToken>>>(SymbolEqualityComparer.Default);
        var semanticModels = new ConcurrentDictionary<SyntaxTree, SemanticModel>();
        var usingAliases = known.HasMicrosoftLogging || known.HasGenericMicrosoftLogger
            ? new UsingAliasCache(context.Compilation)
            : null;

        if (known.HasAnyLoggingLibrary)
        {
            context.RegisterSyntaxNodeAction(
                ctx =>
                {
                    if (IsGeneratedTree(ctx, generatedTrees, generatedTreeDetector))
                    {
                        return;
                    }

                    AnalyzeInvocation(ctx, known, classifier, regexCache, settingsCache);
                },
                SyntaxKind.InvocationExpression);
        }

        if (known.HasMicrosoftLogging)
        {
            context.RegisterSyntaxNodeAction(
                ctx =>
                {
                    if (IsGeneratedTree(ctx, generatedTrees, generatedTreeDetector))
                    {
                        return;
                    }

                    AnalyzeLoggerMessageMethod(
                        ctx,
                        known,
                        regexCache,
                        settingsCache,
                        constTemplateExclusivity,
                        identifierTokensByType,
                        semanticModels,
                        usingAliases!);
                },
                SyntaxKind.MethodDeclaration);
        }

        if (known.HasGenericMicrosoftLogger)
        {
            context.RegisterSyntaxNodeAction(
                ctx =>
                {
                    if (IsGeneratedTree(ctx, generatedTrees, generatedTreeDetector))
                    {
                        return;
                    }

                    AnalyzeConstructor(ctx, classifier, semanticModels, usingAliases!);
                },
                SyntaxKind.ConstructorDeclaration);

            context.RegisterSyntaxNodeAction(
                ctx =>
                {
                    if (IsGeneratedTree(ctx, generatedTrees, generatedTreeDetector))
                    {
                        return;
                    }

                    AnalyzeTypePrimaryConstructor(ctx, classifier, semanticModels, usingAliases!);
                },
                SyntaxKind.ClassDeclaration,
                SyntaxKind.StructDeclaration,
                SyntaxKind.RecordDeclaration,
                SyntaxKind.RecordStructDeclaration);
        }
    }

    private static bool IsGeneratedTree(
        SyntaxNodeAnalysisContext context,
        ConcurrentDictionary<SyntaxTree, bool> generatedTrees,
        Func<SyntaxTree, bool> generatedTreeDetector)
    {
        var tree = context.Node.SyntaxTree;
        return generatedTrees.TryGetValue(tree, out var isGenerated)
            ? isGenerated
            : generatedTrees.GetOrAdd(tree, generatedTreeDetector);
    }

    private static AnalyzerSettings GetSettings(
        SyntaxTree tree,
        AnalyzerOptions options,
        ConcurrentDictionary<SyntaxTree, AnalyzerSettings> cache)
    {
        if (cache.TryGetValue(tree, out var cached))
        {
            return cached;
        }

        var settings = AnalyzerSettings.From(options.AnalyzerConfigOptionsProvider, tree);
        return cache.GetOrAdd(tree, settings);
    }

    private static void ReportGeneratedLoggingSemanticConventions(
        SyntaxNodeAnalysisContext context,
        AnalyzerSettings settings,
        ref TemplateTarget target,
        PropertyHole[] named)
    {
        if (!settings.TemplateNamingIsSemanticConventions)
        {
            return;
        }

        foreach (var hole in named)
        {
            if (PropertyNaming.Suggest(hole.PropertyName, PropertyNamingStyle.SemanticConventions).IndexOf('.') < 0 ||
                target.IsSpecialPlaceholder(hole.PropertyName))
            {
                continue;
            }

            var location = target.ResolveAttributeNameLocation(context.CancellationToken);
            if (location is null)
            {
                return;
            }

            context.ReportDiagnostic(Diagnostic.Create(
                Descriptors.GeneratedLoggingCannotUseSemanticConventions,
                location));
            return;
        }
    }

    private static void AnalyzeInvocation(
        SyntaxNodeAnalysisContext context,
        KnownSymbols known,
        LoggingInvocationClassifier classifier,
        RegexCache regexCache,
        ConcurrentDictionary<SyntaxTree, AnalyzerSettings> settingsCache)
    {
        var invocation = (InvocationExpressionSyntax)context.Node;
        var typeArguments = GetTypeArgumentList(invocation);
        if (!SyntaxFilters.CouldBeLoggingInvocation(invocation, typeArguments))
        {
            return;
        }

        var method = LoggingInvocationClassifier.ResolveMethod(
            context.SemanticModel,
            invocation,
            context.CancellationToken,
            out var isCandidateMethod,
            out var candidateSymbols);
        if (method is null)
        {
            return;
        }

        if (classifier.IsSerilogForContext(method))
        {
            AnalyzeForContext(context, invocation);
        }

        if (classifier.IsSerilogContextProperty(method))
        {
            var pushSettings = GetSettings(invocation.SyntaxTree, context.Options, settingsCache);
            AnalyzeContextProperty(context, invocation, method, pushSettings, regexCache);
        }

        if (classifier.IsStringScope(method))
        {
            AnalyzeStringScope(context, invocation);
            return;
        }

        BoundTemplateArgument? templateOpt = null;
        List<BoundTemplateArgument>? arguments = null;
        if (isCandidateMethod)
        {
            foreach (var candidateSymbol in candidateSymbols)
            {
                if (candidateSymbol is not IMethodSymbol candidateMethod)
                {
                    continue;
                }

                var candidateTemplateName = classifier.GetTemplateParameterName(candidateMethod);
                if (candidateTemplateName is null)
                {
                    continue;
                }

                var candidateTemplate = TemplateArgumentResolver.FindTemplate(
                    context.SemanticModel,
                    invocation,
                    candidateMethod,
                    candidateTemplateName,
                    context.CancellationToken,
                    out var candidateArguments);
                if (candidateTemplate is null ||
                    !IsClearlyString(context.SemanticModel, candidateTemplate.Value.Expression,
                        context.CancellationToken) ||
                    // `LogInformation(EventId, string, ...)` would take the template for the event ID.
                    candidateArguments.Exists(argument =>
                        argument.Ordinal < candidateTemplate.Value.Ordinal &&
                        context.SemanticModel.GetTypeInfo(argument.Expression, context.CancellationToken).Type is
                            { TypeKind: not TypeKind.Error } &&
                        !context.SemanticModel.ClassifyConversion(argument.Expression, argument.Parameter.Type)
                            .IsImplicit))
                {
                    continue;
                }

                method = candidateMethod;
                templateOpt = candidateTemplate;
                arguments = candidateArguments;
                break;
            }
        }
        else
        {
            var templateParameterName = classifier.GetTemplateParameterName(method);
            if (templateParameterName is null)
            {
                return;
            }

            templateOpt = TemplateArgumentResolver.FindTemplate(
                context.SemanticModel,
                invocation,
                method,
                templateParameterName,
                context.CancellationToken,
                out arguments);
        }

        if (templateOpt is null || arguments is null)
        {
            return;
        }

        var template = templateOpt.Value;
        if (template.Expression.ContainsDiagnostics)
        {
            return;
        }

        var isConstant = IsCompileTimeConstant(context.SemanticModel, template.Expression, context.CancellationToken);
        if (!isConstant && !IsForwardedTemplate(context, template.Expression, classifier))
        {
            context.ReportDiagnostic(Diagnostic.Create(
                Descriptors.TemplateIsNotCompileTimeConstant,
                template.Expression.GetLocation()));
        }

        var isDefine = LoggerMessageParameterMapper.IsLoggerMessageDefine(method, known);
        AnalyzeException(context, method, template, arguments, known, skip: isDefine);

        if (!isConstant)
        {
            return;
        }

        if (!LiteralSpanMapper.TryMap(context.SemanticModel, template.Expression, context.CancellationToken,
                out var map))
        {
            if (!LiteralSpanMapper.TryGetConstantText(context.SemanticModel, template.Expression,
                    context.CancellationToken, out var constantText))
            {
                return;
            }

            map = new TemplateSourceMap(
                constantText,
                Array.Empty<MappedChar>(),
                template.Expression,
                allowRewrite: false);
        }

        var target = TemplateTarget.FromMap(map, template.Expression, allowRewrite: true);

        // ZLogger 1.x accepts only numeric holes and throws on named ones. NLog overloads without values
        // print the message verbatim. No hole rule applies to either.
        var isNLog = LoggingInvocationClassifier.IsNLogType(method.ContainingType);
        if (!classifier.IsZLogger(method) &&
            !(isNLog && template.Parameter.Ordinal == method.Parameters.Length - 1))
        {
            var dialect = classifier.GetDialect(method);
            var parsed = MessageTemplateParser.Parse(map.Value, dialect);
            AnalyzeTemplateRules(
                context,
                template,
                arguments,
                parsed,
                ref target,
                map,
                GetSettings(invocation.SyntaxTree, context.Options, settingsCache),
                regexCache,
                classifier.SupportsDestructuringOperator(method),
                // An unrecognized hole can consume an argument, so later ones cannot be matched to holes.
                argumentsAreValues: !isDefine &&
                                    !(dialect == TemplateDialect.MicrosoftOrNLog && parsed.HasUnrecognizedHole),
                // NLog formats a template as positional when its first hole is, so renaming one hole at a
                // time would break the others.
                renameAllTogether: isNLog);
        }

        TemplateStyleRules.AnalyzeTrailingPeriod(
            context,
            context.SemanticModel,
            ref target,
            context.CancellationToken);
    }

    private static void AnalyzeTemplateRules(
        SyntaxNodeAnalysisContext context,
        BoundTemplateArgument template,
        List<BoundTemplateArgument> arguments,
        ParsedTemplate parsed,
        ref TemplateTarget target,
        TemplateSourceMap map,
        AnalyzerSettings settings,
        RegexCache regexCache,
        bool allowDestructuring,
        bool argumentsAreValues,
        bool renameAllTogether)
    {
        if (parsed.PositionalProperties != null)
        {
            TemplateStyleRules.AnalyzePositional(
                context,
                ref target,
                parsed.PositionalProperties,
                templateParameters: null,
                argumentsAreValues
                    ? PropertyArgumentMapper.ArgumentsForPositionalNames(
                        arguments,
                        template,
                        parsed.PositionalProperties.Length)
                    : null,
                settings,
                renameAllTogether);
        }

        if (parsed.NamedProperties is null)
        {
            return;
        }

        var named = parsed.NamedProperties;
        var argumentExpressions = argumentsAreValues && (allowDestructuring || named.Length > 1)
            ? PropertyArgumentMapper.ArgumentsForNamedHoles(arguments, template, named)
            : null;
        var namesComeFromArguments = argumentExpressions is not null && named.Length > 1 &&
                                     !PropertyArgumentMapper.IsOpaqueParamsArray(arguments, template);

        TemplateStyleRules.AnalyzeNamed(
            context,
            ref target,
            named,
            settings,
            regexCache,
            namesComeFromArguments ? argumentExpressions : null,
            uniquifyDuplicates: true);

        if (allowDestructuring && argumentExpressions is not null)
        {
            AnalyzeAnonymousAndComplex(context, argumentExpressions, named, map);
        }
    }

    private static void AnalyzeLoggerMessageMethod(
        SyntaxNodeAnalysisContext context,
        KnownSymbols known,
        RegexCache regexCache,
        ConcurrentDictionary<SyntaxTree, AnalyzerSettings> settingsCache,
        ConcurrentDictionary<ISymbol, bool> constTemplateExclusivity,
        ConcurrentDictionary<INamedTypeSymbol,
            ImmutableDictionary<string, ImmutableArray<SyntaxToken>>> identifierTokensByType,
        ConcurrentDictionary<SyntaxTree, SemanticModel> semanticModels,
        UsingAliasCache usingAliases)
    {
        var methodDecl = (MethodDeclarationSyntax)context.Node;
        if (methodDecl.AttributeLists.Count == 0)
        {
            return;
        }

        var aliases = usingAliases.GetAliases(methodDecl.SyntaxTree, context.CancellationToken);
        if (!SyntaxFilters.HasPotentialLoggerMessageAttribute(methodDecl.AttributeLists, aliases))
        {
            return;
        }

        var method = context.ContainingSymbol as IMethodSymbol
                     ?? context.SemanticModel.GetDeclaredSymbol(methodDecl, context.CancellationToken);
        if (method is null)
        {
            return;
        }

        if (!LoggerMessageAttributeReader.TryFindAttributeForDeclaration(method, methodDecl, known, out var attribute))
        {
            return;
        }

        var settings = GetSettings(methodDecl.SyntaxTree, context.Options, settingsCache);
        string? constantMessage = null;
        var hasKnownConstantMessage =
            !methodDecl.ContainsDiagnostics &&
            LoggerMessageAttributeReader.TryReadConstantMessage(attribute, out constantMessage);
        if (hasKnownConstantMessage && constantMessage is null)
        {
            return;
        }

        var target = TemplateTarget.FromLoggerMessageAttribute(
            hasKnownConstantMessage ? constantMessage : null,
            context.SemanticModel,
            attribute,
            method,
            known,
            constTemplateExclusivity,
            identifierTokensByType,
            semanticModels);

        if (!hasKnownConstantMessage && !target.TryGetMap(context.CancellationToken, out _, out _))
        {
            return;
        }

        var parsed = MessageTemplateParser.Parse(target.Value, TemplateDialect.MicrosoftOrNLog);

        if (parsed.PositionalProperties != null)
        {
            TemplateStyleRules.AnalyzePositional(
                context,
                ref target,
                parsed.PositionalProperties,
                target.GetLoggerMessageTemplateParameters(),
                argumentExpressions: null,
                settings);
        }

        if (parsed.NamedProperties != null)
        {
            ReportGeneratedLoggingSemanticConventions(context, settings, ref target, parsed.NamedProperties);
            TemplateStyleRules.AnalyzeNamed(
                context,
                ref target,
                parsed.NamedProperties,
                settings,
                regexCache);
        }

        TemplateStyleRules.AnalyzeTrailingPeriod(
            context,
            context.SemanticModel,
            ref target,
            context.CancellationToken);
    }

    private static void AnalyzeAnonymousAndComplex(
        SyntaxNodeAnalysisContext context,
        ExpressionSyntax?[] argumentExpressions,
        PropertyHole[] named,
        TemplateSourceMap map)
    {
        for (var i = 0; i < named.Length; i++)
        {
            var hole = named[i];
            if (hole.Destructuring != DestructuringKind.Default)
            {
                continue;
            }

            var expression = argumentExpressions[i];
            if (expression is null)
            {
                continue;
            }

            if (SyntaxFilters.IsSimpleLiteralThatCannotBeExceptionOrComplex(expression))
            {
                continue;
            }

            var type = context.SemanticModel.GetTypeInfo(expression, context.CancellationToken).Type;
            // The compiler also gives some lambdas an anonymous delegate type.
            var isAnonymous = type is { IsAnonymousType: true, TypeKind: TypeKind.Class };
            if (!isAnonymous && !TypeClassifier.NeedsDestructuring(type))
            {
                continue;
            }

            var descriptor = isAnonymous
                ? Descriptors.AnonymousObjectMustBeDestructured
                : Descriptors.ComplexObjectShouldBeDestructured;

            var properties = ImmutableDictionary<string, string?>.Empty
                .Add(FixProperties.InsertLogicalIndex, (hole.StartIndex + 1).ToString(CultureInfo.InvariantCulture));
            context.ReportDiagnostic(Diagnostic.Create(
                descriptor,
                TemplateStyleRules.HoleLocation(map, hole),
                properties));
        }
    }

    private static void AnalyzeException(
        SyntaxNodeAnalysisContext context,
        IMethodSymbol method,
        BoundTemplateArgument template,
        List<BoundTemplateArgument> arguments,
        KnownSymbols known,
        bool skip)
    {
        if (skip)
        {
            return;
        }

        var invalid = FindInvalidExceptionArgument(context, arguments, template, known);
        if (invalid is null)
        {
            return;
        }

        if (!HasExceptionOverload(context, method, invalid, known, template.Parameter.Name))
        {
            return;
        }

        context.ReportDiagnostic(Diagnostic.Create(
            Descriptors.ExceptionPassedAsTemplateArgument,
            invalid.GetLocation()));
    }

    private static ExpressionSyntax? FindInvalidExceptionArgument(
        SyntaxNodeAnalysisContext context,
        List<BoundTemplateArgument> arguments,
        BoundTemplateArgument template,
        KnownSymbols known)
    {
        foreach (var argument in arguments)
        {
            if (argument.Ordinal <= template.Ordinal ||
                !PropertyArgumentMapper.IsTemplateValue(argument.Parameter))
            {
                continue;
            }

            if (argument.Parameter.IsParams && !argument.ExpandedParamsElement)
            {
                foreach (var element in PropertyArgumentMapper.GetArrayElements(argument.Expression))
                {
                    if (IsExceptionValue(context, element, known))
                    {
                        return element;
                    }
                }
            }

            if (IsExceptionValue(context, argument.Expression, known))
            {
                return argument.Expression;
            }
        }

        return null;
    }

    private static bool IsExceptionValue(
        SyntaxNodeAnalysisContext context,
        ExpressionSyntax expression,
        KnownSymbols known) =>
        !SyntaxFilters.IsSimpleLiteralThatCannotBeExceptionOrComplex(expression) &&
        context.SemanticModel.GetTypeInfo(expression, context.CancellationToken).Type is { } type &&
        LoggerMessageParameterMapper.IsException(type, known);

    private static bool HasExceptionOverload(
        SyntaxNodeAnalysisContext context,
        IMethodSymbol method,
        ExpressionSyntax exception,
        KnownSymbols known,
        string templateParameterName)
    {
        var position = context.Node.SpanStart;
        // `Write(...)` in an instance method can call static and instance overloads.
        var allowsBoth = ((InvocationExpressionSyntax)context.Node).Expression is SimpleNameSyntax &&
                         IsInInstanceMethod(
                             context.SemanticModel.GetEnclosingSymbol(position, context.CancellationToken));
        var declared = method.ReducedFrom ?? method;
        for (var type = method.ContainingType; type is not null; type = type.BaseType)
        {
            foreach (var member in type.GetMembers(method.Name))
            {
                if (member is IMethodSymbol candidate &&
                    (candidate.IsStatic == declared.IsStatic || allowsBoth) &&
                    (candidate.IsExtensionMethod || method.ReducedFrom is null) &&
                    AcceptsException(context, candidate, exception, known, templateParameterName) &&
                    context.SemanticModel.IsAccessible(position, candidate))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool AcceptsException(
        SyntaxNodeAnalysisContext context,
        IMethodSymbol method,
        ExpressionSyntax exception,
        KnownSymbols known,
        string templateParameterName)
    {
        var template = method.Parameters.FirstOrDefault(parameter => parameter.Name == templateParameterName);
        return template is not null && method.Parameters.Any(parameter =>
            parameter.Ordinal < template.Ordinal &&
            LoggerMessageParameterMapper.IsException(parameter.Type, known) &&
            (parameter.Type is ITypeParameterSymbol typeParameter
                ? typeParameter.ConstraintTypes.All(constraint =>
                    // `where T : IEquatable<T>` depends on the exception itself.
                    constraint is INamedTypeSymbol { IsGenericType: true } || Accepts(constraint))
                : Accepts(parameter.Type)));

        bool Accepts(ITypeSymbol type) => context.SemanticModel.ClassifyConversion(exception, type).IsImplicit;
    }

    private static bool IsInInstanceMethod(ISymbol? symbol)
    {
        while (symbol is IMethodSymbol { IsStatic: false })
        {
            symbol = symbol.ContainingSymbol;
        }

        return symbol is INamedTypeSymbol;
    }

    private static void AnalyzeStringScope(SyntaxNodeAnalysisContext context, InvocationExpressionSyntax invocation)
    {
        if (invocation.ArgumentList.Arguments.Count != 1)
        {
            return;
        }

        // A string variable can be a deliberate opaque scope; text assembled in place never is.
        var state = invocation.ArgumentList.Arguments[0].Expression;
        var text = LiteralSpanMapper.Unwrap(state);
        if ((text is not InterpolatedStringExpressionSyntax && !text.IsKind(SyntaxKind.AddExpression)) ||
            state.ContainsDiagnostics ||
            IsCompileTimeConstant(context.SemanticModel, state, context.CancellationToken))
        {
            return;
        }

        context.ReportDiagnostic(Diagnostic.Create(
            Descriptors.TemplateIsNotCompileTimeConstant,
            state.GetLocation()));
    }

    private static void AnalyzeContextProperty(
        SyntaxNodeAnalysisContext context,
        InvocationExpressionSyntax invocation,
        IMethodSymbol method,
        AnalyzerSettings settings,
        RegexCache regexCache)
    {
        var boundArguments = TemplateArgumentResolver.MapArguments(
            context.SemanticModel,
            invocation,
            method,
            context.CancellationToken);
        BoundTemplateArgument? nameArgument = null;
        BoundTemplateArgument? valueArgument = null;
        var hasDestructureArgument = false;
        foreach (var bound in boundArguments)
        {
            if (bound.Parameter.Name is "name" or "propertyName")
            {
                nameArgument = bound;
            }
            else if (bound.Parameter.Name == "value")
            {
                valueArgument = bound;
            }
            else if (bound.Parameter.Name == "destructureObjects")
            {
                hasDestructureArgument = true;
            }
        }

        if (nameArgument is { Expression.ContainsDiagnostics: false } name)
        {
            var nameExpression = name.Expression;
            var constant = context.SemanticModel.GetConstantValue(nameExpression, context.CancellationToken);
            if (constant.HasValue && constant.Value is string propertyName &&
                // Serilog itself reads SourceContext, so its name is fixed.
                propertyName is not ("" or "SourceContext"))
            {
                if (!settings.IsIgnored(propertyName, regexCache, DiagnosticIds.InconsistentContextPropertyNaming))
                {
                    var suggested = PropertyNaming.Suggest(
                        propertyName,
                        settings.GetNaming(DiagnosticIds.InconsistentContextPropertyNaming));
                    if (suggested != propertyName && suggested != "SourceContext")
                    {
                        var properties = ImmutableDictionary<string, string?>.Empty
                            .Add(FixProperties.SuggestedName, suggested);
                        context.ReportDiagnostic(Diagnostic.Create(
                            Descriptors.InconsistentContextPropertyNaming,
                            name.Expression.GetLocation(),
                            properties,
                            propertyName,
                            suggested));
                    }
                }
            }
        }

        if (valueArgument is not { } value || hasDestructureArgument)
        {
            return;
        }

        var valueType = context.SemanticModel.GetTypeInfo(value.Expression, context.CancellationToken).Type;
        if (!TypeClassifier.NeedsDestructuring(valueType))
        {
            return;
        }

        context.ReportDiagnostic(Diagnostic.Create(
            Descriptors.ComplexObjectInContextShouldBeDestructured,
            invocation.GetLocation()));
    }

    private static void AnalyzeForContext(
        SyntaxNodeAnalysisContext context,
        InvocationExpressionSyntax invocation)
    {
        var typeArguments = GetTypeArgumentList(invocation);
        if (typeArguments is null || typeArguments.Arguments.Count != 1)
        {
            return;
        }

        var containingType = invocation.FirstAncestorOrSelf<TypeDeclarationSyntax>();
        if (containingType is null)
        {
            return;
        }

        var containingSymbol = context.SemanticModel.GetDeclaredSymbol(containingType, context.CancellationToken);
        var typeArg = context.SemanticModel.GetTypeInfo(typeArguments.Arguments[0], context.CancellationToken).Type;
        if (containingSymbol is null || typeArg is null ||
            !IsMismatchedCategory(containingSymbol, typeArg) ||
            IsLoggerForCreatedObject(context, invocation, typeArg))
        {
            return;
        }

        context.ReportDiagnostic(Diagnostic.Create(
            Descriptors.ContextualLoggerMismatch,
            invocation.GetLocation()));
    }

    // The author of an open type parameter does not choose the category, so it cannot be wrong here.
    private static bool IsMismatchedCategory(INamedTypeSymbol containing, ITypeSymbol category) =>
        category.TypeKind is not (TypeKind.Error or TypeKind.TypeParameter) &&
        !SymbolEqualityComparer.Default.Equals(containing, category) &&
        containing.ToDisplayString() != category.ToDisplayString();

    // `new Worker(Log.ForContext<Worker>())` creates the logger for the object that receives it.
    private static bool IsLoggerForCreatedObject(
        SyntaxNodeAnalysisContext context,
        InvocationExpressionSyntax invocation,
        ITypeSymbol category) =>
        invocation.Parent is ArgumentSyntax { Parent.Parent: BaseObjectCreationExpressionSyntax creation } &&
        SymbolEqualityComparer.Default.Equals(
            context.SemanticModel.GetTypeInfo(creation, context.CancellationToken).Type,
            category);

    private static void AnalyzeConstructor(
        SyntaxNodeAnalysisContext context,
        LoggingInvocationClassifier classifier,
        ConcurrentDictionary<SyntaxTree, SemanticModel> semanticModels,
        UsingAliasCache usingAliases)
    {
        var constructor = (ConstructorDeclarationSyntax)context.Node;
        if (constructor.ParameterList.Parameters.Count == 0)
        {
            return;
        }

        AnalyzeLoggerParameters(
            context,
            constructor.ParameterList,
            isConstructor: true,
            classifier,
            semanticModels,
            usingAliases);
    }

    private static void AnalyzeTypePrimaryConstructor(
        SyntaxNodeAnalysisContext context,
        LoggingInvocationClassifier classifier,
        ConcurrentDictionary<SyntaxTree, SemanticModel> semanticModels,
        UsingAliasCache usingAliases)
    {
        var typeDecl = (TypeDeclarationSyntax)context.Node;
        if (typeDecl.ParameterList is null || typeDecl.ParameterList.Parameters.Count == 0)
        {
            return;
        }

        AnalyzeLoggerParameters(
            context,
            typeDecl.ParameterList,
            isConstructor: false,
            classifier,
            semanticModels,
            usingAliases);
    }

    private static void AnalyzeLoggerParameters(
        SyntaxNodeAnalysisContext context,
        ParameterListSyntax parameterList,
        bool isConstructor,
        LoggingInvocationClassifier classifier,
        ConcurrentDictionary<SyntaxTree, SemanticModel> semanticModels,
        UsingAliasCache usingAliases)
    {
        var aliases = usingAliases.GetAliases(parameterList.SyntaxTree, context.CancellationToken);
        INamedTypeSymbol? containing = null;
        var resolvedContaining = false;
        List<Location>? mismatches = null;

        foreach (var parameter in parameterList.Parameters)
        {
            if (parameter.Type is null ||
                !SyntaxFilters.CouldBeGenericLoggerParameter(parameter.Type, aliases))
            {
                continue;
            }

            var type = context.SemanticModel.GetTypeInfo(parameter.Type, context.CancellationToken).Type;
            if (type is null || !classifier.IsGenericMicrosoftLogger(type, out var typeArgument) ||
                typeArgument is null)
            {
                continue;
            }

            if (!resolvedContaining)
            {
                containing = isConstructor
                    ? context.ContainingSymbol?.ContainingType
                      ?? context.SemanticModel.GetDeclaredSymbol(context.Node, context.CancellationToken)
                          ?.ContainingType
                    : context.ContainingSymbol as INamedTypeSymbol
                      ?? context.SemanticModel.GetDeclaredSymbol(context.Node, context.CancellationToken)
                          as INamedTypeSymbol;
                resolvedContaining = true;
            }

            if (containing is null)
            {
                return;
            }

            if (SymbolEqualityComparer.Default.Equals(containing, typeArgument))
            {
                // The type has its own logger; the others are there to be passed on.
                return;
            }

            if (IsMismatchedCategory(containing, typeArgument) &&
                !IsPassedToCreatedObject(context, containing, type, typeArgument, semanticModels))
            {
                (mismatches ??= new List<Location>()).Add(parameter.Type.GetLocation());
            }
        }

        if (mismatches is null)
        {
            return;
        }

        foreach (var location in mismatches)
        {
            context.ReportDiagnostic(Diagnostic.Create(Descriptors.ContextualLoggerMismatch, location));
        }
    }

    // `Parser Create() => new Parser(_logger)` needs an `ILogger<Parser>`.
    private static bool IsPassedToCreatedObject(
        SyntaxNodeAnalysisContext context,
        INamedTypeSymbol containing,
        ITypeSymbol loggerType,
        ITypeSymbol category,
        ConcurrentDictionary<SyntaxTree, SemanticModel> semanticModels)
    {
        foreach (var reference in containing.DeclaringSyntaxReferences)
        {
            var declaration = reference.GetSyntax(context.CancellationToken);
            var model = ConstTemplateMapper.GetModel(context.SemanticModel, declaration.SyntaxTree, semanticModels);
            foreach (var node in declaration.DescendantNodes(node =>
                         node == declaration || node is not TypeDeclarationSyntax))
            {
                if (node is BaseObjectCreationExpressionSyntax { ArgumentList.Arguments: { Count: > 0 } arguments } &&
                    SymbolEqualityComparer.Default.Equals(
                        model.GetTypeInfo(node, context.CancellationToken).Type, category) &&
                    arguments.Any(argument => SymbolEqualityComparer.Default.Equals(
                        model.GetTypeInfo(argument.Expression, context.CancellationToken).Type, loggerType)))
                {
                    return true;
                }
            }
        }

        return false;
    }

    // A wrapper that declares its own template parameter is checked at its call sites instead.
    private static bool IsForwardedTemplate(
        SyntaxNodeAnalysisContext context,
        ExpressionSyntax expression,
        LoggingInvocationClassifier classifier) =>
        context.SemanticModel.GetSymbolInfo(expression, context.CancellationToken).Symbol is IParameterSymbol
        {
            ContainingSymbol: IMethodSymbol wrapper
        } parameter &&
        classifier.GetTemplateParameterName(wrapper) == parameter.Name &&
        !IsAssigned(parameter, wrapper, context.CancellationToken);

    private static bool IsAssigned(IParameterSymbol parameter, IMethodSymbol method,
        CancellationToken cancellationToken)
    {
        foreach (var reference in method.DeclaringSyntaxReferences)
        {
            foreach (var node in reference.GetSyntax(cancellationToken).DescendantNodes())
            {
                if (node is AssignmentExpressionSyntax { Left: IdentifierNameSyntax target } &&
                    target.Identifier.ValueText == parameter.Name)
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool IsCompileTimeConstant(SemanticModel model, ExpressionSyntax expression,
        CancellationToken cancellationToken)
    {
        if (expression is LiteralExpressionSyntax literal && literal.IsKind(SyntaxKind.StringLiteralExpression))
        {
            return true;
        }

        var constant = model.GetConstantValue(expression, cancellationToken);
        return constant.HasValue
            ? constant.Value is null or string
            : model.GetSymbolInfo(expression, cancellationToken).Symbol is IFieldSymbol
            {
                Name: nameof(string.Empty), ContainingType.SpecialType: SpecialType.System_String
            };
    }

    private static bool IsClearlyString(
        SemanticModel model,
        ExpressionSyntax expression,
        CancellationToken cancellationToken)
    {
        var constant = model.GetConstantValue(expression, cancellationToken);
        return constant is { HasValue: true, Value: string } ||
               model.GetTypeInfo(expression, cancellationToken).Type?.SpecialType == SpecialType.System_String;
    }

    private static TypeArgumentListSyntax? GetTypeArgumentList(InvocationExpressionSyntax invocation)
    {
        switch (invocation.Expression)
        {
            case GenericNameSyntax generic:
                return generic.TypeArgumentList;
            case MemberAccessExpressionSyntax { Name: GenericNameSyntax genericName }:
                return genericName.TypeArgumentList;
            case MemberBindingExpressionSyntax { Name: GenericNameSyntax genericName }:
                return genericName.TypeArgumentList;
            default:
                return null;
        }
    }
}

internal static class FixProperties
{
    public const string SuggestedName = nameof(SuggestedName);
    public const string PropertyName = nameof(PropertyName);
    public const string InsertLogicalIndex = nameof(InsertLogicalIndex);
    public const string NameLogicalStart = nameof(NameLogicalStart);
    public const string NameLogicalLength = nameof(NameLogicalLength);
    public const string AllowRewrite = nameof(AllowRewrite);
    public const string QualifiedSuggestedName = nameof(QualifiedSuggestedName);
    public const string TemplateNames = nameof(TemplateNames);
}
