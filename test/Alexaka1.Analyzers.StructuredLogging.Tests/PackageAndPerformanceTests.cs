using System.Collections.Immutable;
using System.ComponentModel;
using System.Diagnostics;
using System.IO.Compression;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;

using Alexaka1.Analyzers.StructuredLogging.CodeFixes;
using Alexaka1.Analyzers.StructuredLogging.Tests.Infrastructure;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Diagnostics.Telemetry;
using Microsoft.CodeAnalysis.Text;

using Xunit;

namespace Alexaka1.Analyzers.StructuredLogging.Tests;

[CollectionDefinition("PackageAndPerformance", DisableParallelization = true)]
public sealed class PackageAndPerformanceCollection;

[Collection("PackageAndPerformance")]
public sealed class PackageAndPerformanceTests
{
    // These ceilings cover the allocation delta between this analyzer and a
    // no-op analyzer over the same compilation on a warmed process. Retune
    // after SDK or Roslyn upgrades. Keep docs/performance-policy.md in sync.
    private static readonly TimeSpan MaxWallClock = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan MaxAnalyzerExecution = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan MaxFastWarmAnalyzerExecution = TimeSpan.FromMilliseconds(100);
    private const long FixAllAllocationLimitBytes = 200 * 1024 * 1024;
    private const long UnrelatedAllocationDeltaLimitBytes = 16 * 1024 * 1024;
    private const long LoggingAllocationDeltaLimitBytes = 8 * 1024 * 1024;
    private const long VariableLoggingAllocationDeltaLimitBytes = 15 * 1024 * 1024;
    private const long AttributedMethodsAllocationDeltaLimitBytes = 32 * 1024 * 1024;
    private const long GenericConstructorsAllocationDeltaLimitBytes = 80 * 1024 * 1024;
    private const long PartialTypeAllocationDeltaLimitBytes = 8 * 1024 * 1024;
    private readonly ITestOutputHelper _output;

    public PackageAndPerformanceTests(ITestOutputHelper output)
    {
        _output = output;
    }

    [Fact]
    public void Release_notes_filter_only_generated_maintenance_entries()
    {
        using var temp = TemporaryDirectory.Create("sla-release-");
        var changelog = Path.Combine(temp.DirectoryPath, "CHANGELOG.md");
        var generated = Path.Combine(temp.DirectoryPath, "generated.md");
        var notes = Path.Combine(temp.DirectoryPath, "notes.md");
        const string current = """
                               ## 1.0.0

                               * docs: configure rule severity by @dev in https://github.com/org/repo/pull/1
                               """;
        File.WriteAllText(changelog, $"# Package\n\n{current}\n\n## 0.9.0\n\nOlder release.");
        const string maintenance = """
                                   ## What's Changed
                                   * chore(deps): update SDK by @dev in https://github.com/org/repo/pull/2
                                   * fix(ci, release): retry publish by @dev in https://github.com/org/repo/pull/3
                                   """;
        const string credits = """
                               ## New Contributors
                               * @dev made their first contribution in https://github.com/org/repo/pull/4

                               **Full Changelog**: https://github.com/org/repo/compare/v0.9.0...v1.0.0
                               """;
        File.WriteAllText(generated, $"""
                                      {maintenance}

                                      ## Fixes
                                      * fix(analyzer, ci): support raw strings by @dev in https://github.com/org/repo/pull/4
                                      * Test: cover raw strings by @dev in https://github.com/org/repo/pull/5
                                      * Improve diagnostics by @dev in https://github.com/org/repo/pull/6

                                      {credits}
                                      """.ReplaceLineEndings("\r\n"));

        var command = $"run --file build/extract-changelog.cs -- \"{changelog}\" \"{generated}\" \"{notes}\"";
        RunDotNet(command);

        Assert.Equal($"""
                      {current}

                      ## Fixes
                      * fix(analyzer, ci): support raw strings by @dev in https://github.com/org/repo/pull/4
                      * Improve diagnostics by @dev in https://github.com/org/repo/pull/6

                      {credits}
                      """, File.ReadAllText(notes).TrimEnd(), ignoreLineEndingDifferences: true);

        File.WriteAllText(generated, maintenance);
        RunDotNet(command);
        Assert.Equal(current, File.ReadAllText(notes).TrimEnd(), ignoreLineEndingDifferences: true);
    }

    [Theory]
    [InlineData(
        typeof(MoveExceptionArgumentCodeFixProvider),
        "MoveExceptionArgumentCodeFixProvider",
        """logger.LogError("Order {OrderId} failed {Error}", id, ex);""",
        """logger.LogError(ex, "Order {OrderId} failed", id);""")]
    [InlineData(
        typeof(ConvertInterpolatedTemplateCodeFixProvider),
        "ConvertInterpolatedTemplateCodeFixProvider.Leaf",
        """logger.LogInformation($"Handled order {id}");""",
        """logger.LogInformation("Handled order {Id}", id);""")]
    public async Task Fix_all_does_not_bind_the_file_again_for_each_call(
        Type codeFixType, string equivalenceKey, string call, string expected)
    {
        const long maxAllocatedBytes = 250 * 1024 * 1024;
        await AnalyzerTestHost.FixAllAsync(CreateSource(2, call), codeFixType, equivalenceKey);

        var before = GC.GetTotalAllocatedBytes(precise: true);
        var updated = await AnalyzerTestHost.FixAllAsync(CreateSource(500, call), codeFixType, equivalenceKey);
        var allocated = GC.GetTotalAllocatedBytes(precise: true) - before;

        _output.WriteLine($"{codeFixType.Name} fix-all alloc={allocated}");
        Assert.Equal(CreateSource(500, expected), updated);
        Assert.True(allocated < maxAllocatedBytes, $"Fix All allocated {allocated} bytes (limit {maxAllocatedBytes})");

        static string CreateSource(int count, string call) =>
            "using System; using Microsoft.Extensions.Logging; class C(ILogger logger) {\n" +
            string.Concat(Enumerable.Range(0, count)
                .Select(i => $"    void M{i}(int id, Exception ex) {{ {call} }}\n")) +
            "}";
    }

    [Fact]
    public void Packed_nupkg_has_analyzers_and_no_lib()
    {
        using var package = Pack();
        using var zip = ZipFile.OpenRead(package.PackagePath);
        var entries = zip.Entries.Select(e => e.FullName.Replace('\\', '/')).ToArray();

        var analyzerEntries = entries
            .Where(e => e.StartsWith("analyzers/", StringComparison.Ordinal))
            .OrderBy(e => e, StringComparer.Ordinal)
            .ToArray();
        Assert.Equal(
            [
                "analyzers/dotnet/cs/Alexaka1.Analyzers.StructuredLogging.CodeFixes.dll",
                "analyzers/dotnet/cs/Alexaka1.Analyzers.StructuredLogging.dll"
            ],
            analyzerEntries);
        Assert.DoesNotContain(entries, e => e.StartsWith("lib/", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(entries,
            e => e.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) &&
                 Path.GetFileNameWithoutExtension(e)
                     .StartsWith("Microsoft.CodeAnalysis", StringComparison.OrdinalIgnoreCase));

        var metadata = ReadPackageMetadata(zip);
        var dependencies = metadata.Element(metadata.Name.Namespace + "dependencies");
        Assert.True(
            dependencies is null || !dependencies.Elements().Any(),
            "The analyzer-only package must not declare NuGet dependencies.");
        Assert.Equal(
            "true",
            metadata.Element(metadata.Name.Namespace + "developmentDependency")?.Value,
            ignoreCase: true);
    }

    [Fact]
    public void Packed_nupkg_declares_mit_license_and_ships_license_file()
    {
        using var package = Pack();
        using var zip = ZipFile.OpenRead(package.PackagePath);
        var metadata = ReadPackageMetadata(zip);
        var license = metadata.Element(metadata.Name.Namespace + "license");

        Assert.Equal("MIT", license?.Value);
        Assert.Equal("expression", license?.Attribute("type")?.Value);
        Assert.Equal(
            "Copyright (c) 2026 Alex Martossy (alexaka1)",
            metadata.Element(metadata.Name.Namespace + "copyright")?.Value);
        Assert.Contains(zip.Entries, entry => entry.FullName == "LICENSE");
    }

    [Fact]
    public void Packed_analyzer_excludes_workspaces_references()
    {
        using var package = Pack();
        using var zip = ZipFile.OpenRead(package.PackagePath);

        var analyzerReferences = ReadAssemblyReferences(
            zip,
            "analyzers/dotnet/cs/Alexaka1.Analyzers.StructuredLogging.dll");
        Assert.DoesNotContain(analyzerReferences, IsWorkspacesAssembly);

        var codeFixReferences = ReadAssemblyReferences(
            zip,
            "analyzers/dotnet/cs/Alexaka1.Analyzers.StructuredLogging.CodeFixes.dll");
        Assert.Contains(codeFixReferences, IsWorkspacesAssembly);
    }

    [Fact]
    public void Packed_package_is_consumed_by_real_package_reference()
    {
        using var package = Pack();
        using var consumer = TemporaryDirectory.Create("sla-consumer-");
        using var feed = TemporaryDirectory.Create("sla-feed-");
        using var packages = TemporaryDirectory.Create("sla-packages-");

        var packageFileName = Path.GetFileName(package.PackagePath);
        File.Copy(package.PackagePath, Path.Combine(feed.DirectoryPath, packageFileName));
        var metadata = ReadPackageMetadata(package);
        var packageId = metadata.Element(metadata.Name.Namespace + "id")?.Value
                        ?? throw new InvalidOperationException("Packed package nuspec has no id.");
        var packageVersion = metadata.Element(metadata.Name.Namespace + "version")?.Value
                             ?? throw new InvalidOperationException("Packed package nuspec has no version.");
        var projectPath = Path.Combine(consumer.DirectoryPath, "Consumer.csproj");
        var sourcePath = Path.Combine(consumer.DirectoryPath, "Program.cs");
        var sarifPath = Path.Combine(consumer.DirectoryPath, "consumer.sarif");
        var nugetConfigPath = Path.Combine(consumer.DirectoryPath, "nuget.config");

        File.WriteAllText(
            projectPath,
            $"""
             <Project Sdk="Microsoft.NET.Sdk">
               <PropertyGroup>
                 <OutputType>Exe</OutputType>
                 <TargetFramework>net11.0</TargetFramework>
                 <ImplicitUsings>enable</ImplicitUsings>
                 <Nullable>enable</Nullable>
                 <TreatWarningsAsErrors>false</TreatWarningsAsErrors>
               </PropertyGroup>
               <ItemGroup>
                 <PackageReference Include="{packageId}" Version="{packageVersion}" />
                 <PackageReference Include="Serilog" Version="4.4.0" />
               </ItemGroup>
             </Project>
             """);
        File.WriteAllText(
            sourcePath,
            /*lang=csharp*/ """
                            using Serilog;

                            public static class Program
                            {
                                public static void Main()
                                {
                                    Log.Logger.Information("{myProperty}", 1);
                                }
                            }
                            """);
        new XDocument(
                new XElement("configuration",
                    new XElement("packageSources",
                        new XElement("clear"),
                        new XElement("add",
                            new XAttribute("key", "packed-package"),
                            new XAttribute("value", feed.DirectoryPath)),
                        new XElement("add",
                            new XAttribute("key", "nuget.org"),
                            new XAttribute("value", "https://api.nuget.org/v3/index.json"),
                            new XAttribute("protocolVersion", "3")))))
            .Save(nugetConfigPath);

        try
        {
            RunDotNet(
                $"restore \"{projectPath}\" --configfile \"{nugetConfigPath}\" --packages \"{packages.DirectoryPath}\" --no-cache --nologo --verbosity quiet",
                packages.DirectoryPath);
            RunDotNet(
                $"build \"{projectPath}\" --configuration Release --no-restore --nologo -v:minimal -p:ErrorLog=\"{sarifPath}%2cversion=2.1\"",
                packages.DirectoryPath);

            Assert.True(File.Exists(sarifPath), $"Expected ErrorLog SARIF at {sarifPath}.");
            var diagnostics = ParseActiveAaslDiagnostics(sarifPath);
            Assert.Contains(diagnostics, diagnostic => diagnostic.RuleId == "AASL0009");

            var outputDirectory = Path.Combine(consumer.DirectoryPath, "bin", "Release", "net11.0");
            Assert.True(Directory.Exists(outputDirectory), "Consumer build did not produce an output directory.");
            var outputDlls = Directory.GetFiles(outputDirectory, "*.dll", SearchOption.AllDirectories);
            Assert.Contains(outputDlls, path =>
                string.Equals(Path.GetFileName(path), "Consumer.dll", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(outputDlls, path =>
                Path.GetFileName(path).StartsWith("Alexaka1.Analyzers.StructuredLogging",
                    StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(outputDlls, path =>
                Path.GetFileNameWithoutExtension(path)
                    .StartsWith("Microsoft.CodeAnalysis", StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            TryMoveToTrash(sarifPath);
        }
    }

    [Fact]
    public void Modern_sdk_host_analyzes_nlog6_params_span_overloads()
    {
        using var consumer = TemporaryDirectory.Create("sla-nlog6-span-");
        var repo = FindRepoRoot();
        var analyzerProject = Path.Combine(
            repo,
            "src",
            "Alexaka1.Analyzers.StructuredLogging",
            "Analyzer.csproj");
        var projectPath = Path.Combine(consumer.DirectoryPath, "NLogSpanConsumer.csproj");
        var sourcePath = Path.Combine(consumer.DirectoryPath, "Program.cs");
        var sarifPath = Path.Combine(consumer.DirectoryPath, "nlog6-span.sarif");

        File.WriteAllText(
            projectPath,
            $"""
             <Project Sdk="Microsoft.NET.Sdk">
               <PropertyGroup>
                 <OutputType>Library</OutputType>
                 <TargetFramework>net11.0</TargetFramework>
                 <ImplicitUsings>enable</ImplicitUsings>
                 <Nullable>enable</Nullable>
                 <TreatWarningsAsErrors>false</TreatWarningsAsErrors>
               </PropertyGroup>
               <ItemGroup>
                 <ProjectReference Include="{analyzerProject}" OutputItemType="Analyzer" ReferenceOutputAssembly="false" />
                 <PackageReference Include="NLog" Version="{PackageVersionMatrix.NLogLatest}" />
               </ItemGroup>
             </Project>
             """);
        File.WriteAllText(
            sourcePath,
            /*lang=csharp*/ """
                            using System;
                            using NLog;

                            public static class SpanCalls
                            {
                                public static void Check(Logger logger, Exception ex, Exception otherEx)
                                {
                                    logger.Info("{A} {B} {C} {D}", 1, 2, 3, ex);
                                    logger.Info(message: "{A} {B} {C} {D}", 1, 2, 3, ex);
                                    logger.Info("{A} {B} {C} {D}", 1, 2, 3, new { Value = 5 });
                                    logger.Info(message: "{A} {B} {C} {D}", 1, 2, 3, new { Value = 5 });
                                    logger.Info(ex, "{A}", new { Value = 5 });
                                    logger.Info(ex, "{A}", otherEx);
                                    logger.Info(ex, "{A} {B}", otherEx, 1);
                                    ReadOnlySpan<object?> explicitSpan = [1];
                                    logger.Info(ex, "{A}", explicitSpan);
                                    logger.Failed("{A}", ex);
                                }
                            }

                            public static class Extensions
                            {
                                extension(Logger logger)
                                {
                                    [MessageTemplateFormatMethod("template")]
                                    public void Failed(string template, params object[] args) { }
                                    [MessageTemplateFormatMethod("template")]
                                    public void Failed(Exception error, string template, params object[] args) { }
                                }
                            }
                            """);

        try
        {
            RunDotNet(
                $"build \"{projectPath}\" --configuration Release --nologo -v:minimal -p:ErrorLog=\"{sarifPath}%2cversion=2.1\"");

            Assert.True(File.Exists(sarifPath), $"Expected ErrorLog SARIF at {sarifPath}.");
            var diagnostics = ParseActiveAaslDiagnostics(sarifPath);
            Assert.Equal(
                Ordered(
                [
                    new SarifDiagnostic("AASL0005", "Program.cs", 8, 49),
                    new SarifDiagnostic("AASL0005", "Program.cs", 9, 58),
                    new SarifDiagnostic("AASL0001", "Program.cs", 10, 34),
                    new SarifDiagnostic("AASL0001", "Program.cs", 11, 43),
                    new SarifDiagnostic("AASL0001", "Program.cs", 12, 26),
                    new SarifDiagnostic("AASL0005", "Program.cs", 13, 32),
                    new SarifDiagnostic("AASL0005", "Program.cs", 14, 36),
                    new SarifDiagnostic("AASL0005", "Program.cs", 17, 30)
                ]),
                diagnostics);
        }
        finally
        {
            if (File.Exists(sarifPath))
            {
                TryMoveToTrash(sarifPath);
            }
        }
    }

    [Fact]
    public void Modern_roslyn_host_fixes_nlog6_params_span_overloads()
    {
        using var harness = TemporaryDirectory.Create("sla-nlog6-span-fixes-");
        var analyzerDll = typeof(StructuredLoggingAnalyzer).Assembly.Location;
        var codeFixesDll = typeof(MoveExceptionArgumentCodeFixProvider).Assembly.Location;
        var projectPath = Path.Combine(harness.DirectoryPath, "ModernSpanFixes.csproj");
        var programPath = Path.Combine(harness.DirectoryPath, "Program.cs");

        File.WriteAllText(
            projectPath,
            $"""
             <Project Sdk="Microsoft.NET.Sdk">
               <PropertyGroup>
                 <OutputType>Exe</OutputType>
                 <TargetFramework>net11.0</TargetFramework>
                 <ImplicitUsings>enable</ImplicitUsings>
                 <Nullable>enable</Nullable>
               </PropertyGroup>
               <ItemGroup>
                 <Reference Include="Alexaka1.Analyzers.StructuredLogging">
                   <HintPath>{analyzerDll}</HintPath>
                 </Reference>
                 <Reference Include="Alexaka1.Analyzers.StructuredLogging.CodeFixes">
                   <HintPath>{codeFixesDll}</HintPath>
                 </Reference>
                 <PackageReference Include="Microsoft.CodeAnalysis.CSharp.Workspaces" Version="5.0.0" />
                 <PackageReference Include="NLog" Version="{PackageVersionMatrix.NLogLatest}" />
               </ItemGroup>
             </Project>
             """);
        File.WriteAllText(
            programPath,
            /*lang=csharp*/ """
                            using System.Collections.Immutable;
                            using Alexaka1.Analyzers.StructuredLogging;
                            using Alexaka1.Analyzers.StructuredLogging.CodeFixes;
                            using Microsoft.CodeAnalysis;
                            using Microsoft.CodeAnalysis.CodeActions;
                            using Microsoft.CodeAnalysis.CodeFixes;
                            using Microsoft.CodeAnalysis.CSharp;
                            using Microsoft.CodeAnalysis.CSharp.Syntax;
                            using Microsoft.CodeAnalysis.Diagnostics;
                            using Microsoft.CodeAnalysis.Text;

                            var references = CreateReferences();

                            await VerifySpanOverloadAndFixAsync(
                                "using System;\nusing NLog;\nclass C { void M(Logger logger, Exception ex) { logger.Info(\"{A} {B} {C} {D}\", 1, 2, 3, ex); } }\n",
                                "using System;\nusing NLog;\nclass C { void M(Logger logger, Exception ex) { logger.Info(ex, \"{A} {B} {C}\", 1, 2, 3); } }\n",
                                "AASL0005",
                                new MoveExceptionArgumentCodeFixProvider(),
                                references);

                            await VerifySpanOverloadAndFixAsync(
                                "using System;\nusing NLog;\nclass C { void M(Logger logger, Exception ex) { logger.Info(message: \"{A} {B} {C} {D}\", 1, 2, 3, ex); } }\n",
                                "using System;\nusing NLog;\nclass C { void M(Logger logger, Exception ex) { logger.Info(ex, message: \"{A} {B} {C}\", 1, 2, 3); } }\n",
                                "AASL0005",
                                new MoveExceptionArgumentCodeFixProvider(),
                                references);

                            await VerifySpanOverloadAndFixAsync(
                                "using System;\nusing NLog;\nclass C { void M(Logger logger, Exception ex) { logger.Info(\"{0} {1} {2} {3}\", 1, 2, 3, ex); } }\n",
                                "using System;\nusing NLog;\nclass C { void M(Logger logger, Exception ex) { logger.Info(ex, \"{0} {1} {2}\", 1, 2, 3); } }\n",
                                "AASL0005",
                                new MoveExceptionArgumentCodeFixProvider(),
                                references);

                            await VerifySpanOverloadAndNoFixAsync(
                                "using System;\nusing NLog;\nclass C { void M(Logger logger, Exception ex) { logger.Info(\"{0} {1} {2} {3}\", 1, ex, 2, 3); } }\n",
                                "AASL0005",
                                new MoveExceptionArgumentCodeFixProvider(),
                                references);

                            await VerifySpanOverloadAndNoFixAsync(
                                "using System;\nusing NLog;\nclass C { void M(Logger logger, Exception ex, int userId, int orderId) { logger.Info(ex, \"{1} {0}\", userId, orderId); } }\n",
                                "AASL0008",
                                new RenameTemplatePropertyCodeFixProvider(),
                                references);

                            await VerifySpanOverloadAndFixAsync(
                                "using System;\nusing NLog;\nclass C { void M(Logger logger, Exception ex, int userId, int orderId) { logger.Info(ex, \"{0} {1}\", userId, orderId); } }\n",
                                "using System;\nusing NLog;\nclass C { void M(Logger logger, Exception ex, int userId, int orderId) { logger.Info(ex, \"{UserId} {OrderId}\", userId, orderId); } }\n",
                                "AASL0008",
                                new RenameTemplatePropertyCodeFixProvider(),
                                references);

                            await VerifySpanOverloadAndFixAsync(
                                "using System;\nusing NLog;\nclass C { void M(Logger logger, Exception ex) { logger.Info((\"{0} {1} {2} \") + \"{3}\", 1, 2, 3, ex); } }\n",
                                "using System;\nusing NLog;\nclass C { void M(Logger logger, Exception ex) { logger.Info(ex, (\"{0} {1} {2} \") + \"\", 1, 2, 3); } }\n",
                                "AASL0005",
                                new MoveExceptionArgumentCodeFixProvider(),
                                references);

                            await VerifySpanOverloadAndNoFixAsync(
                                "using System;\nusing NLog;\nclass C { void M(Logger logger, Exception ex) { const string Message = \"{A} {Error} {B} {C}\"; logger.Info(Message, 1, ex, 2, 3); } }\n",
                                "AASL0005",
                                new MoveExceptionArgumentCodeFixProvider(),
                                references);

                            await VerifySpanOverloadAndNoFixAsync(
                                "using System;\nusing NLog;\nclass C { static bool Try(out Exception ex) { ex = new Exception(); return true; } void M(Logger logger) { logger.Info(\"{A} {B} {C} {D}\", Try(out var ex), 2, 3, ex); } }\n",
                                "AASL0005",
                                new MoveExceptionArgumentCodeFixProvider(),
                                references);

                            await VerifySpanOverloadAndNoFixAsync(
                                "using System;\nusing NLog;\nclass C { static bool Try(out Exception ex) { ex = new Exception(); return true; } void M(Logger logger) { Exception ex; logger.Info(\"{A} {B} {C} {Error}\", Try(out ex), 2, 3, ex); } }\n",
                                "AASL0005",
                                new MoveExceptionArgumentCodeFixProvider(),
                                references);

                            await VerifySpanOverloadAndFixAsync(
                                "using System;\nusing NLog;\nclass C { void M(Logger logger, Exception ex) { logger.Info(\"{A} {B} {C} \" + \"\"\"{Error}\"\"\", 1, 2, 3, ex); } }\n",
                                "using System;\nusing NLog;\nclass C { void M(Logger logger, Exception ex) { logger.Info(ex, \"{A} {B} {C} \" + \"\", 1, 2, 3); } }\n",
                                "AASL0005",
                                new MoveExceptionArgumentCodeFixProvider(),
                                references);

                            await VerifySpanOverloadAndFixAsync(
                                "#nullable enable\nusing System;\nusing NLog;\nclass C { void M(Logger? logger, Exception ex) { logger?.Info(\"{A} {B} {C} {D}\", 1, 2, 3, ex); } }\n",
                                "#nullable enable\nusing System;\nusing NLog;\nclass C { void M(Logger? logger, Exception ex) { logger?.Info(ex, \"{A} {B} {C}\", 1, 2, 3); } }\n",
                                "AASL0005",
                                new MoveExceptionArgumentCodeFixProvider(),
                                references);

                            await VerifyFixAsync(
                                "using System;\nusing NLog;\nclass C { void M(Logger logger, Exception ex) { logger.Error(\"Something failed\", ex); } }\n",
                                "using System;\nusing NLog;\nclass C { void M(Logger logger, Exception ex) { logger.Error(ex, \"Something failed\"); } }\n",
                                "AASL0005",
                                new MoveExceptionArgumentCodeFixProvider(),
                                references);

                            static ImmutableArray<MetadataReference> CreateReferences()
                            {
                                var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                                if (AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") is string tpa)
                                {
                                    foreach (var p in tpa.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
                                    {
                                        paths.Add(p);
                                    }
                                }

                                paths.Add(typeof(NLog.Logger).Assembly.Location);
                                return paths.Select(p => (MetadataReference)MetadataReference.CreateFromFile(p)).ToImmutableArray();
                            }

                            static async Task<(Document Document, ImmutableArray<Diagnostic> Diagnostics)> AnalyzeSpanAsync(
                                string source,
                                string diagnosticId,
                                ImmutableArray<MetadataReference> references)
                            {
                                using var workspace = new AdhocWorkspace();
                                var projectId = ProjectId.CreateNewId();
                                var documentId = DocumentId.CreateNewId(projectId);
                                var solution = workspace.CurrentSolution
                                    .AddProject(projectId, "SpanFixTest", "SpanFixTest", LanguageNames.CSharp)
                                    .WithProjectCompilationOptions(projectId, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary))
                                    .WithProjectParseOptions(projectId, new CSharpParseOptions(LanguageVersion.CSharp13))
                                    .AddMetadataReferences(projectId, references)
                                    .AddDocument(documentId, "Test.cs", SourceText.From(source));
                                var document = solution.GetDocument(documentId)!;
                                var compilation = (await document.Project.GetCompilationAsync())!;
                                var model = (await document.GetSemanticModelAsync())!;
                                var root = (await document.GetSyntaxRootAsync())!;
                                var invocation = root.DescendantNodes()
                                    .OfType<InvocationExpressionSyntax>()
                                    .Single(i => i.Expression is MemberAccessExpressionSyntax { Name.Identifier.ValueText: "Info" } ||
                                                 i.Expression is MemberBindingExpressionSyntax { Name.Identifier.ValueText: "Info" });
                                var method = (IMethodSymbol)model.GetSymbolInfo(invocation).Symbol!;
                                var lastParam = method.Parameters[^1];
                                if (!lastParam.IsParams || lastParam.Type.Name != "ReadOnlySpan")
                                {
                                    throw new InvalidOperationException($"Expected params ReadOnlySpan overload, got {method}.");
                                }

                                var cwa = compilation.WithAnalyzers(ImmutableArray.Create<DiagnosticAnalyzer>(new StructuredLoggingAnalyzer()));
                                var diagnostics = (await cwa.GetAnalyzerDiagnosticsAsync())
                                    .Where(d => d.Id == diagnosticId)
                                    .OrderBy(d => d.Location.SourceSpan.Start)
                                    .ToImmutableArray();
                                if (diagnostics.Length == 0)
                                {
                                    throw new InvalidOperationException($"Expected diagnostic {diagnosticId} on:\n{source}");
                                }

                                return (document, diagnostics);
                            }

                            static async Task<List<CodeAction>> CollectActionsAsync(Document document, Diagnostic diagnostic, CodeFixProvider provider)
                            {
                                var actions = new List<CodeAction>();
                                await provider.RegisterCodeFixesAsync(new CodeFixContext(
                                    document,
                                    diagnostic,
                                    (action, _) => actions.Add(action),
                                    CancellationToken.None));
                                return actions;
                            }

                            static async Task VerifyFixAsync(
                                string source,
                                string expected,
                                string diagnosticId,
                                CodeFixProvider provider,
                                ImmutableArray<MetadataReference> references)
                            {
                                using var workspace = new AdhocWorkspace();
                                var projectId = ProjectId.CreateNewId();
                                var documentId = DocumentId.CreateNewId(projectId);
                                var solution = workspace.CurrentSolution
                                    .AddProject(projectId, "SpanFixTest", "SpanFixTest", LanguageNames.CSharp)
                                    .WithProjectCompilationOptions(projectId, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary))
                                    .WithProjectParseOptions(projectId, new CSharpParseOptions(LanguageVersion.CSharp13))
                                    .AddMetadataReferences(projectId, references)
                                    .AddDocument(documentId, "Test.cs", SourceText.From(source));
                                var document = solution.GetDocument(documentId)!;
                                var compilation = (await document.Project.GetCompilationAsync())!;
                                var cwa = compilation.WithAnalyzers(ImmutableArray.Create<DiagnosticAnalyzer>(new StructuredLoggingAnalyzer()));
                                var diagnostics = (await cwa.GetAnalyzerDiagnosticsAsync())
                                    .Where(d => d.Id == diagnosticId)
                                    .OrderBy(d => d.Location.SourceSpan.Start)
                                    .ToImmutableArray();
                                if (diagnostics.Length == 0)
                                {
                                    throw new InvalidOperationException($"Expected diagnostic {diagnosticId} on:\n{source}");
                                }

                                var actions = await CollectActionsAsync(document, diagnostics[0], provider);
                                if (actions.Count == 0)
                                {
                                    throw new InvalidOperationException($"Expected a code fix for {diagnosticId} on:\n{source}");
                                }

                                var operations = await actions[0].GetOperationsAsync(CancellationToken.None);
                                var apply = operations.OfType<ApplyChangesOperation>().Single();
                                var updated = apply.ChangedSolution.GetDocument(document.Id)!;
                                var actual = (await updated.GetTextAsync()).ToString();
                                if (!string.Equals(actual, expected, StringComparison.Ordinal))
                                {
                                    throw new InvalidOperationException($"Fix mismatch for {diagnosticId}.\nExpected:\n{expected}\nActual:\n{actual}");
                                }
                            }

                            static async Task VerifySpanOverloadAndFixAsync(
                                string source,
                                string expected,
                                string diagnosticId,
                                CodeFixProvider provider,
                                ImmutableArray<MetadataReference> references)
                            {
                                var (document, diagnostics) = await AnalyzeSpanAsync(source, diagnosticId, references);
                                var actions = await CollectActionsAsync(document, diagnostics[0], provider);
                                if (actions.Count == 0)
                                {
                                    throw new InvalidOperationException($"Expected a code fix for {diagnosticId} on:\n{source}");
                                }

                                var operations = await actions[0].GetOperationsAsync(CancellationToken.None);
                                var apply = operations.OfType<ApplyChangesOperation>().Single();
                                var updated = apply.ChangedSolution.GetDocument(document.Id)!;
                                var actual = (await updated.GetTextAsync()).ToString();
                                if (!string.Equals(actual, expected, StringComparison.Ordinal))
                                {
                                    throw new InvalidOperationException($"Fix mismatch for {diagnosticId}.\nExpected:\n{expected}\nActual:\n{actual}");
                                }
                            }

                            static async Task VerifySpanOverloadAndNoFixAsync(
                                string source,
                                string diagnosticId,
                                CodeFixProvider provider,
                                ImmutableArray<MetadataReference> references)
                            {
                                var (document, diagnostics) = await AnalyzeSpanAsync(source, diagnosticId, references);
                                foreach (var diagnostic in diagnostics)
                                {
                                    var actions = await CollectActionsAsync(document, diagnostic, provider);
                                    if (actions.Count > 0)
                                    {
                                        throw new InvalidOperationException($"Expected no code fix for {diagnosticId} on:\n{source}\nGot: {actions[0].Title}");
                                    }
                                }
                            }
                            """);

        RunDotNet($"run --project \"{projectPath}\" --configuration Release --nologo");
    }

    [Fact]
    public async Task Analyzer_handles_large_unrelated_compilation()
    {
        var outcome = await RunPerformanceGateAsync(
            "unrelated compilation",
            CreateUnrelatedSource(4000),
            UnrelatedAllocationDeltaLimitBytes,
            TestContext.Current.CancellationToken);
        Assert.Empty(AaslDiagnostics(outcome.Diagnostics));
    }

    [Fact]
    public async Task Analyzer_handles_many_attributed_methods()
    {
        var outcome = await RunPerformanceGateAsync(
            "attributed methods",
            CreateAttributedMethodsSource(3000),
            AttributedMethodsAllocationDeltaLimitBytes,
            TestContext.Current.CancellationToken);
        Assert.Empty(AaslDiagnostics(outcome.Diagnostics));
    }

    [Fact]
    public async Task Analyzer_handles_many_constructors_with_generic_parameters()
    {
        var outcome = await RunPerformanceGateAsync(
            "generic constructor parameters",
            CreateGenericConstructorsSource(3000),
            GenericConstructorsAllocationDeltaLimitBytes,
            TestContext.Current.CancellationToken,
            maxAnalyzerExecution: MaxFastWarmAnalyzerExecution);
        Assert.Empty(AaslDiagnostics(outcome.Diagnostics));
    }

    // An editor asks for one document. Looking for `new Worker(_logger)` must not bind the method
    // bodies of the other files that declare the type.
    [Fact]
    public async Task Analyzer_does_not_bind_other_files_of_a_partial_type()
    {
        var outcome = await RunPerformanceGateAsync(
            "partial type",
            """
            using Microsoft.Extensions.Logging;
            public class Worker { }
            public partial class Service { public Service(ILogger<Worker> logger) { } }
            """,
            PartialTypeAllocationDeltaLimitBytes,
            TestContext.Current.CancellationToken,
            unopenedSources: [("/0/Service.Methods.cs", CreateObjectCreationsSource(400))]);
        Assert.Equal("AASL0004", Assert.Single(AaslDiagnostics(outcome.Diagnostics)).Id);
    }

    [Fact]
    public async Task Analyzer_registers_no_node_actions_without_logging_references()
    {
        var outcome = await AnalyzerTestHost.AnalyzeAsync(
            CreateUnrelatedSource(4000),
            // The source matches the unrelated-compilation gate; only its reference set differs.
            references: NuGetPackageResolver.GetReferences(),
            cancellationToken: TestContext.Current.CancellationToken);

        AssertTelemetryShape(outcome.Telemetry, expectedSyntaxNodeActions: 0);
        Assert.Empty(AaslDiagnostics(outcome.Diagnostics));
    }

    [Fact]
    public async Task Analyzer_handles_many_logging_calls()
    {
        var outcome = await RunPerformanceGateAsync(
            "logging compilation",
            CreateLoggingSource(500),
            LoggingAllocationDeltaLimitBytes,
            TestContext.Current.CancellationToken);
        Assert.Empty(AaslDiagnostics(outcome.Diagnostics));
    }

    // `LogInformation("{Id}", id)` needs to know whether `id` is the params array. Asking IOperation
    // builds the operation tree of the whole method body, so the surrounding code matters here.
    [Fact]
    public async Task Analyzer_handles_logging_calls_with_a_single_variable()
    {
        var outcome = await RunPerformanceGateAsync(
            "single-variable logging",
            CreateVariableLoggingSource(500),
            VariableLoggingAllocationDeltaLimitBytes,
            TestContext.Current.CancellationToken);
        Assert.Empty(AaslDiagnostics(outcome.Diagnostics));
    }

    [Fact]
    public async Task Analyzer_handles_many_logger_message_constants()
    {
        const string label = "logger message constants";
        var source = CreateLoggerMessageConstantSource(480);
        var cancellationToken = TestContext.Current.CancellationToken;
        _ = await AnalyzerTestHost.AnalyzeAsync(
            source,
            concurrentAnalysis: false,
            cancellationToken: cancellationToken);
        var outcome = await AnalyzerTestHost.AnalyzeAsync(
            source,
            concurrentAnalysis: false,
            cancellationToken: cancellationToken);

        AssertTelemetryShape(outcome.Telemetry);
        _output.WriteLine(
            $"{label} wall={outcome.WallClock.TotalMilliseconds:F0}ms exec={outcome.Telemetry.ExecutionTime.TotalMilliseconds:F0}ms concurrent={outcome.Telemetry.Concurrent}");
        Assert.True(
            outcome.Telemetry.ExecutionTime < MaxFastWarmAnalyzerExecution,
            $"{label} analyzer execution took {outcome.Telemetry.ExecutionTime}");
        Assert.Empty(AaslDiagnostics(outcome.Diagnostics));
    }

    [Fact]
    public async Task Move_exception_fix_handles_many_nested_functions()
    {
        const long allocationLimitBytes = 100 * 1024 * 1024;
        await VerifyAsync(1);
        var allocatedBefore = GC.GetTotalAllocatedBytes(precise: true);
        await VerifyAsync(200);
        var allocated = GC.GetTotalAllocatedBytes(precise: true) - allocatedBefore;
        _output.WriteLine($"move-exception-fix alloc={allocated}");
        Assert.InRange(allocated, 0, allocationLimitBytes);

        static Task VerifyAsync(int functionCount)
        {
            var functions = string.Concat(Enumerable.Range(0, functionCount).Select(i =>
                $"Func<int, int> f{i} = x => {{ var y = x + {i}; foreach (var c in y.ToString()) y += c; return y; }};\n"));

            string Source(string call) =>
                $"using System;\nusing Serilog;\n{functions}var ex = new Exception();\n{call}\n";

            return AnalyzerTestHost.VerifyFixAsync(
                Source("""Log.Error("{A} {Ex}", f0(1), {|AASL0005:ex|});"""),
                Source("""Log.Error(ex, "{A}", f0(1));"""),
                "AASL0005",
                typeof(MoveExceptionArgumentCodeFixProvider));
        }
    }

    [Fact]
    public async Task Analyzer_handles_concurrent_multifile_compilation_with_global_using_aliases()
    {
        const string source = /*lang=csharp*/ """
                                              global using AliasedLogger = Microsoft.Extensions.Logging.ILogger<Other>;
                                              global using AliasedLogMessageAttribute = Microsoft.Extensions.Logging.LoggerMessageAttribute;
                                              public sealed class Other { }
                                              """;
        var additional = Enumerable.Range(0, 16)
            .Select(i => (
                $"/0/Service{i}.cs",
                $$"""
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
                  """))
            .ToArray();

        var cancellationToken = TestContext.Current.CancellationToken;
        var sequential = await AnalyzerTestHost.AnalyzeAsync(
            source,
            additionalSources: additional,
            concurrentAnalysis: false,
            cancellationToken: cancellationToken);
        AssertTelemetryShape(sequential.Telemetry);
        var expected = DiagnosticKeys(sequential.Diagnostics);
        Assert.Equal(16, sequential.Diagnostics.Count(d => d.Id == "AASL0004"));
        Assert.Equal(16, sequential.Diagnostics.Count(d => d.Id == "AASL0009"));
        Assert.Equal(16, sequential.Diagnostics.Count(d => d.Id == "AASL0011"));

        var concurrentRuns = await Task.WhenAll(
            Enumerable.Range(0, 4).Select(_ => AnalyzerTestHost.AnalyzeAsync(
                source,
                additionalSources: additional,
                concurrentAnalysis: true,
                cancellationToken: cancellationToken)));

        foreach (var run in concurrentRuns)
        {
            AssertTelemetryShape(run.Telemetry);
            Assert.Equal(expected, DiagnosticKeys(run.Diagnostics));
            Assert.True(
                run.Telemetry.ExecutionTime < MaxAnalyzerExecution,
                $"Multi-file aliased analysis took {run.Telemetry.ExecutionTime}");
        }
    }

    [Fact]
    public async Task Analyzer_reports_concurrent_execution_and_action_telemetry()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var cold = await AnalyzerTestHost.AnalyzeAsync(CreateLoggingSource(200), cancellationToken: cancellationToken);
        var warm = await AnalyzerTestHost.AnalyzeAsync(CreateLoggingSource(200), cancellationToken: cancellationToken);

        AssertTelemetryShape(cold.Telemetry);
        AssertTelemetryShape(warm.Telemetry);
        _output.WriteLine(
            $"cold wall={cold.WallClock.TotalMilliseconds:F0}ms exec={cold.Telemetry.ExecutionTime.TotalMilliseconds:F0}ms; warm wall={warm.WallClock.TotalMilliseconds:F0}ms exec={warm.Telemetry.ExecutionTime.TotalMilliseconds:F0}ms");
        Assert.True(
            cold.Telemetry.ExecutionTime < MaxAnalyzerExecution,
            $"Cold analyzer execution took {cold.Telemetry.ExecutionTime}");
        Assert.True(
            warm.Telemetry.ExecutionTime < MaxAnalyzerExecution,
            $"Warm analyzer execution took {warm.Telemetry.ExecutionTime}");
        Assert.Empty(AaslDiagnostics(cold.Diagnostics));
        Assert.Empty(AaslDiagnostics(warm.Diagnostics));
    }

    [Fact]
    public async Task Analyzer_concurrent_runs_are_deterministic()
    {
        var source = /*lang=csharp*/ """
                                     using Serilog;
                                     public static class Program
                                     {
                                         public static void Main()
                                         {
                                             Log.Logger.Information("{myProperty}", 1);
                                             Log.Logger.Information("{Value}", 1);
                                             Log.Logger.Information("Done.");
                                             Log.Logger.Information("{0}", 1);
                                         }
                                     }
                                     """;
        var additional = Enumerable.Range(0, 8)
            .Select(i => (
                $"/0/File{i}.cs",
                $$"""
                  using Serilog;
                  public static class C{{i}}
                  {
                      public static void M()
                      {
                          Log.Logger.Information("{myProperty}", {{i}});
                          Log.Logger.Information("Done.");
                      }
                  }
                  """))
            .ToArray();

        var cancellationToken = TestContext.Current.CancellationToken;
        var sequential = await AnalyzerTestHost.AnalyzeAsync(
            source,
            additionalSources: additional,
            concurrentAnalysis: false,
            cancellationToken: cancellationToken);
        AssertTelemetryShape(sequential.Telemetry);

        var concurrentTasks = Enumerable.Range(0, 8)
            .Select(_ => AnalyzerTestHost.AnalyzeAsync(
                source,
                additionalSources: additional,
                cancellationToken: cancellationToken))
            .ToArray();
        var concurrent = await Task.WhenAll(concurrentTasks);

        var expected = DiagnosticKeys(sequential.Diagnostics);
        Assert.NotEmpty(expected);
        foreach (var run in concurrent)
        {
            AssertTelemetryShape(run.Telemetry);
            Assert.Equal(expected, DiagnosticKeys(run.Diagnostics));
        }
    }

    [Theory]
    [InlineData(
        typeof(RenameTemplatePropertyCodeFixProvider),
        "RenameTemplatePropertyCodeFixProvider.Leaf",
        """Log.Information("Handled {orderId}", id);""",
        """Log.Information("Handled {OrderId}", id);""")]
    [InlineData(
        typeof(RemoveTrailingPeriodCodeFixProvider),
        nameof(RemoveTrailingPeriodCodeFixProvider),
        """Log.Information("Handled {OrderId}.", id);""",
        """Log.Information("Handled {OrderId}", id);""")]
    [InlineData(
        typeof(AddDestructuringCodeFixProvider),
        nameof(AddDestructuringCodeFixProvider),
        """Log.Information("Handled {Order}", new { Id = id });""",
        """Log.Information("Handled {@Order}", new { Id = id });""")]
    [InlineData(
        typeof(RenameContextPropertyCodeFixProvider),
        nameof(RenameContextPropertyCodeFixProvider),
        """LogContext.PushProperty("orderId", id);""",
        """LogContext.PushProperty("OrderId", id);""")]
    [InlineData(
        typeof(AddContextDestructuringCodeFixProvider),
        nameof(AddContextDestructuringCodeFixProvider),
        """LogContext.PushProperty("Order", new Order());""",
        """LogContext.PushProperty("Order", new Order(), destructureObjects: true);""")]
    public async Task Fix_all_does_not_copy_the_file_for_each_fix(
        Type codeFixType, string equivalenceKey, string call, string expected)
    {
        await AnalyzerTestHost.RunFixAllAsync(CreateSource(2, call), codeFixType, equivalenceKey);

        var before = GC.GetTotalAllocatedBytes(precise: true);
        var updated = await AnalyzerTestHost.RunFixAllAsync(CreateSource(2_000, call), codeFixType, equivalenceKey);
        var allocated = GC.GetTotalAllocatedBytes(precise: true) - before;

        _output.WriteLine($"{codeFixType.Name} fix-all alloc={allocated}");
        Assert.Equal(CreateSource(2_000, expected).ToString(), updated?.ToString());
        Assert.True(
            allocated < FixAllAllocationLimitBytes,
            $"Fix All allocated {allocated} bytes (limit {FixAllAllocationLimitBytes})");

        static SourceText CreateSource(int count, string call) => SourceText.From(
            "using Serilog; using Serilog.Context; class Order { public int Id { get; set; } } class C {\n" +
            string.Concat(Enumerable.Range(0, count).Select(i => $"    void M{i}(int id) {{ {call} }}\n")) +
            "}");
    }

    [Fact]
    public async Task Invalid_editorconfig_does_not_throw()
    {
        var source = /*lang=csharp*/ """
                                     using Serilog;
                                     public static class Program
                                     {
                                         public static void Main()
                                         {
                                             Log.Logger.Information("{myProperty}", 1);
                                         }
                                     }
                                     """;
        var diagnostics = await AnalyzerTestHost.GetDiagnosticsAsync(
            source,
            editorConfig: "dotnet_code_quality.AASL.ignored_properties_regex = (unclosed");
        Assert.Contains(diagnostics, d => d.Id == "AASL0009");
    }

    [Theory]
    [InlineData("samples/Net11Example/Net11Example.csproj", "samples/Net11Example/bin/Release/net11.0",
        "Net11Example.dll")]
    [InlineData("samples/Net11BlazorExample/Net11BlazorExample.csproj",
        "samples/Net11BlazorExample/bin/Release/net11.0", "Net11BlazorExample.dll")]
    [InlineData("samples/NetStandard20Example/NetStandard20Example.csproj",
        "samples/NetStandard20Example/bin/Release/netstandard2.0", "NetStandard20Example.dll")]
    [InlineData("samples/Net472Example/Net472Example.csproj", "samples/Net472Example/bin/Release/net472",
        "Net472Example.dll")]
    public void Sample_build_reports_aasl_diagnostics_and_does_not_copy_analyzer_assemblies(
        string relativeProject,
        string relativeOutput,
        string outputAssembly)
    {
        var repo = FindRepoRoot();
        var project = Path.Combine(repo, relativeProject.Replace('/', Path.DirectorySeparatorChar));
        Assert.True(File.Exists(project), "Sample project missing: " + project);

        var projectDir = Path.GetDirectoryName(project)!;
        var sarif = Path.Combine(projectDir, "dotnet-build-error.sarif");
        try
        {
            RunDotNet($"clean \"{project}\" -c Release --nologo");
            var log = RunDotNet(
                $"build \"{project}\" -c Release --no-incremental --nologo -v:minimal -p:ErrorLog=dotnet-build-error.sarif%2cversion=2.1");
            Assert.True(File.Exists(sarif), $"Expected ErrorLog SARIF at {sarif}. Build output:\n{log}");
            Assert.Equal(ReadExpectedSampleDiagnostics(projectDir), ParseActiveAaslDiagnostics(sarif));
        }
        finally
        {
            if (File.Exists(sarif))
            {
                TryMoveToTrash(sarif);
            }
        }

        var output = Path.Combine(repo, relativeOutput.Replace('/', Path.DirectorySeparatorChar));
        Assert.True(Directory.Exists(output), "Sample build did not produce output directory: " + output);
        Assert.False(File.Exists(Path.Combine(output, "expected-diagnostics.json")),
            "Sample diagnostic expectations must not be copied to consumer output.");
        var dlls = Directory.GetFiles(output, "*.dll");
        Assert.Contains(dlls,
            path => string.Equals(Path.GetFileName(path), outputAssembly, StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(dlls,
            path => string.Equals(Path.GetFileName(path), "Alexaka1.Analyzers.StructuredLogging.dll",
                StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(dlls,
            path => string.Equals(Path.GetFileName(path), "Alexaka1.Analyzers.StructuredLogging.CodeFixes.dll",
                StringComparison.OrdinalIgnoreCase));
    }

    private async Task<AnalysisOutcome> RunPerformanceGateAsync(
        string label,
        string source,
        long maxAllocationDeltaBytes,
        CancellationToken cancellationToken,
        TimeSpan? maxAnalyzerExecution = null,
        IReadOnlyList<(string Path, string Text)>? unopenedSources = null)
    {
        _ = await AnalyzerTestHost.AnalyzeAgainstControlAsync(
            source,
            EmptyAnalyzer.Instance,
            unopenedSources,
            cancellationToken);
        var measured = await AnalyzerTestHost.AnalyzeAgainstControlAsync(
            source,
            EmptyAnalyzer.Instance,
            unopenedSources,
            cancellationToken);
        var outcome = measured.Analyzer;
        var executionLimit = maxAnalyzerExecution ?? MaxAnalyzerExecution;

        AssertTelemetryShape(outcome.Telemetry);
        _output.WriteLine(
            $"{label} wall={outcome.WallClock.TotalMilliseconds:F0}ms exec={outcome.Telemetry.ExecutionTime.TotalMilliseconds:F0}ms analyzer-alloc={outcome.AllocatedBytes} control-alloc={measured.ControlAllocatedBytes} delta-alloc={measured.AllocationDeltaBytes} concurrent={outcome.Telemetry.Concurrent}");
        Assert.True(outcome.WallClock < MaxWallClock, $"{label} took {outcome.WallClock}");
        Assert.True(
            outcome.Telemetry.ExecutionTime < executionLimit,
            $"{label} analyzer execution took {outcome.Telemetry.ExecutionTime} (limit {executionLimit})");
        Assert.True(
            measured.AllocationDeltaBytes < maxAllocationDeltaBytes,
            $"{label} allocation delta was {measured.AllocationDeltaBytes} bytes (limit {maxAllocationDeltaBytes}; analyzer {outcome.AllocatedBytes}; control {measured.ControlAllocatedBytes})");
        return outcome;
    }

    private static string[] ReadAssemblyReferences(ZipArchive zip, string entryName)
    {
        var entry = zip.GetEntry(entryName);
        Assert.NotNull(entry);
        using var entryStream = entry.Open();
        using var assemblyStream = new MemoryStream();
        entryStream.CopyTo(assemblyStream);
        assemblyStream.Position = 0;
        using var peReader = new PEReader(assemblyStream);
        var metadata = peReader.GetMetadataReader();
        return metadata.AssemblyReferences
            .Select(handle => metadata.GetString(metadata.GetAssemblyReference(handle).Name))
            .ToArray();
    }

    private static bool IsWorkspacesAssembly(string assemblyName) =>
        string.Equals(assemblyName, "Microsoft.CodeAnalysis.Workspaces", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(assemblyName, "Microsoft.CodeAnalysis.CSharp.Workspaces", StringComparison.OrdinalIgnoreCase);

    private static void AssertTelemetryShape(
        AnalyzerTelemetryInfo telemetry,
        int expectedSyntaxNodeActions = 4)
    {
        Assert.True(telemetry.Concurrent, "Analyzer must enable concurrent execution.");
        Assert.Equal(1, telemetry.CompilationStartActionsCount);
        Assert.Equal(expectedSyntaxNodeActions, telemetry.SyntaxNodeActionsCount);
        Assert.Equal(0, telemetry.SyntaxTreeActionsCount);
        Assert.Equal(0, telemetry.SemanticModelActionsCount);
        Assert.Equal(0, telemetry.OperationActionsCount);
        Assert.Equal(0, telemetry.SymbolActionsCount);
    }

    private static string CreateUnrelatedSource(int callCount)
    {
        var builder = new StringBuilder();
        builder.AppendLine("using System;");
        builder.AppendLine("public static class Program {");
        builder.AppendLine("public static void Main() {");
        for (var i = 0; i < callCount; i++)
        {
            builder.AppendLine($"Console.WriteLine({i});");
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
            builder.AppendLine($"[Obsolete] public static void Method{i}() {{ }}");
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
            builder.AppendLine(
                $"public class C{i} {{ public C{i}(List<int> list, int? number, IEnumerable<string> values) {{ }} }}");
        }

        return builder.ToString();
    }

    private static string CreateObjectCreationsSource(int methodCount)
    {
        var builder = new StringBuilder();
        builder.AppendLine("using System.Linq;");
        builder.AppendLine("public record Item(int Id, string Name);");
        builder.AppendLine("public partial class Service {");
        for (var i = 0; i < methodCount; i++)
        {
            builder.AppendLine($$"""
                                 public Item Create{{i}}(int id, Item[] items) {
                                     var names = items.Where(item => item.Id > id).Select(item => item.Name).ToList();
                                     return new Item(id + names.Count, names.FirstOrDefault() ?? "none");
                                 }
                                 """);
        }

        builder.AppendLine("}");
        return builder.ToString();
    }

    private static string CreateLoggerMessageConstantSource(int methodCount)
    {
        var builder = new StringBuilder();
        builder.AppendLine("using Microsoft.Extensions.Logging;");
        builder.AppendLine("public static partial class Log {");
        for (var i = 0; i < methodCount; i++)
        {
            builder.AppendLine($"private const string Message{i} = \"Value {{Value{i}}}\";");
        }

        for (var i = 0; i < methodCount; i++)
        {
            builder.AppendLine($"[LoggerMessage(EventId = {i}, Level = LogLevel.Information, Message = Message{i})]");
            builder.AppendLine($"public static partial void Write{i}(ILogger logger, int Value{i});");
        }

        builder.AppendLine("}");
        return builder.ToString();
    }

    private static string CreateLoggingSource(int callCount)
    {
        var builder = new StringBuilder();
        builder.AppendLine("using Serilog;");
        builder.AppendLine("public static class Program {");
        builder.AppendLine("public static void Main() {");
        for (var i = 0; i < callCount; i++)
        {
            builder.AppendLine($"Log.Logger.Information(\"Value {{Value{i}}}\", {i});");
        }

        builder.AppendLine("}}");
        return builder.ToString();
    }

    private static string CreateVariableLoggingSource(int methodCount)
    {
        var builder = new StringBuilder();
        builder.AppendLine("using Microsoft.Extensions.Logging;");
        builder.AppendLine("public static class Program {");
        for (var i = 0; i < methodCount; i++)
        {
            builder.AppendLine($$"""
                                 public static int Run{{i}}(ILogger logger, int id, string text) {
                                     var total = id;
                                     foreach (var part in text.Split(',')) { total += part.Trim().Length * 2 + id; }
                                     logger.LogInformation("Order {OrderId}", id);
                                     return string.IsNullOrEmpty(text) ? total : total + text.IndexOf(';') + id;
                                 }
                                 """);
        }

        builder.AppendLine("}");
        return builder.ToString();
    }

    private static IEnumerable<Diagnostic> AaslDiagnostics(IEnumerable<Diagnostic> diagnostics) =>
        diagnostics.Where(d => d.Id.StartsWith("AASL", StringComparison.Ordinal));

    private static string[] DiagnosticKeys(IEnumerable<Diagnostic> diagnostics) =>
        AaslDiagnostics(diagnostics)
            .Select(d =>
                $"{d.Id}:{d.Location.GetLineSpan().Path}:{d.Location.SourceSpan.Start}:{d.Location.SourceSpan.Length}:{d.GetMessage()}")
            .OrderBy(key => key, StringComparer.Ordinal)
            .ToArray();

    private static SarifDiagnostic[] ReadExpectedSampleDiagnostics(string projectDir)
    {
        using var stream = File.OpenRead(Path.Combine(projectDir, "expected-diagnostics.json"));
        using var doc = JsonDocument.Parse(stream);
        return Ordered(doc.RootElement.EnumerateArray().Select(d => new SarifDiagnostic(
            d.GetProperty("ruleId").GetString()!,
            d.GetProperty("file").GetString()!,
            d.GetProperty("line").GetInt32(),
            d.GetProperty("column").GetInt32())));
    }

    private readonly record struct SarifDiagnostic(string RuleId, string FileName, int Line, int Column);

    private static SarifDiagnostic[] ParseActiveAaslDiagnostics(string sarifPath)
    {
        using var stream = File.OpenRead(sarifPath);
        using var doc = JsonDocument.Parse(stream);
        var diagnostics = new List<SarifDiagnostic>();
        if (!doc.RootElement.TryGetProperty("runs", out var runs))
        {
            return [];
        }

        foreach (var run in runs.EnumerateArray())
        {
            if (!run.TryGetProperty("results", out var results))
            {
                continue;
            }

            foreach (var result in results.EnumerateArray())
            {
                if (!IsActiveSarifResult(result))
                {
                    continue;
                }

                if (!result.TryGetProperty("ruleId", out var ruleId) ||
                    ruleId.GetString() is not { } id ||
                    !id.StartsWith("AASL", StringComparison.Ordinal))
                {
                    continue;
                }

                Assert.True(
                    TryReadPrimaryLocation(result, out var fileName, out var line, out var column),
                    $"Active AASL diagnostic '{id}' has no readable primary location.");

                diagnostics.Add(new SarifDiagnostic(id, fileName, line, column));
            }
        }

        return Ordered(diagnostics);
    }

    private static SarifDiagnostic[] Ordered(IEnumerable<SarifDiagnostic> diagnostics) =>
        diagnostics
            .OrderBy(d => d.RuleId, StringComparer.Ordinal)
            .ThenBy(d => d.FileName, StringComparer.Ordinal)
            .ThenBy(d => d.Line)
            .ThenBy(d => d.Column)
            .ToArray();

    private static bool TryReadPrimaryLocation(
        JsonElement result,
        out string fileName,
        out int line,
        out int column)
    {
        fileName = "";
        line = 0;
        column = 0;
        if (!result.TryGetProperty("locations", out var locations) ||
            locations.GetArrayLength() == 0)
        {
            return false;
        }

        var physical = locations[0].GetProperty("physicalLocation");
        var uri = physical.GetProperty("artifactLocation").GetProperty("uri").GetString();
        if (string.IsNullOrEmpty(uri))
        {
            return false;
        }

        var region = physical.GetProperty("region");
        fileName = Path.GetFileName(uri.Replace('\\', '/'));
        line = region.GetProperty("startLine").GetInt32();
        column = region.GetProperty("startColumn").GetInt32();
        return true;
    }

    private static bool IsActiveSarifResult(JsonElement result)
    {
        if (!result.TryGetProperty("suppressions", out var suppressions) ||
            suppressions.ValueKind != JsonValueKind.Array)
        {
            return true;
        }

        return suppressions.GetArrayLength() == 0;
    }

    private static PackedPackage Pack()
    {
        var repo = FindRepoRoot();
        var packProject = Path.Combine(repo, "pack", "Alexaka1.Analyzers.StructuredLogging", "Package.csproj");
        var output = Path.Combine(Path.GetTempPath(), "sla-pack-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(output);
        try
        {
            RunDotNet($"pack \"{packProject}\" -c Release -o \"{output}\" --nologo");
            var nupkg = Directory.GetFiles(output, "Alexaka1.Analyzers.StructuredLogging.*.nupkg").Single();
            return new PackedPackage(output, nupkg);
        }
        catch
        {
            TryMoveToTrash(output);
            throw;
        }
    }

    private static string RunDotNet(string arguments, string? packagesDirectory = null)
    {
        var psi = new ProcessStartInfo("dotnet", arguments)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            WorkingDirectory = FindRepoRoot()
        };
        psi.Environment["MSBUILDDISABLENODEREUSE"] = "1";
        psi.Environment["DOTNET_SKIP_FIRST_TIME_EXPERIENCE"] = "1";
        psi.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        if (packagesDirectory is not null)
        {
            psi.Environment["NUGET_PACKAGES"] = packagesDirectory;
        }

        using var process = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start dotnet.");
        var stdoutTask = process.StandardOutput.ReadToEndAsync();
        var stderrTask = process.StandardError.ReadToEndAsync();

        if (!process.WaitForExit(TimeSpan.FromMinutes(2)))
        {
            var killFailure = TryKill(process);
            _ = process.WaitForExit(TimeSpan.FromSeconds(5));
            var timeoutOutput = CompletedProcessOutput(stdoutTask, stderrTask);
            throw new TimeoutException(
                $"dotnet {arguments} timed out after two minutes.{Environment.NewLine}{timeoutOutput}",
                killFailure);
        }

        if (!Task.WaitAll([stdoutTask, stderrTask], TimeSpan.FromSeconds(5)))
        {
            throw new TimeoutException($"dotnet {arguments} output did not complete after the process exited.");
        }

        var output = stdoutTask.Result + Environment.NewLine + stderrTask.Result;
        Assert.True(process.ExitCode == 0, output);
        return output;
    }

    private static Exception? TryKill(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }

            return null;
        }
        catch (Exception exception) when (exception is InvalidOperationException or Win32Exception)
        {
            return exception;
        }
    }

    private static string CompletedProcessOutput(Task<string> stdoutTask, Task<string> stderrTask)
    {
        if (!Task.WaitAll([stdoutTask, stderrTask], TimeSpan.FromSeconds(5)))
        {
            return "Process output was not available before the timeout.";
        }

        return stdoutTask.Result + Environment.NewLine + stderrTask.Result;
    }

#pragma warning disable RS1036, RS1038, RS1041 // This analyzer exists only as a no-op allocation control.
    [DiagnosticAnalyzer(LanguageNames.CSharp)]
    private sealed class EmptyAnalyzer : DiagnosticAnalyzer
    {
        public static readonly EmptyAnalyzer Instance = new();

        public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [];

        public override void Initialize(AnalysisContext context)
        {
            context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
            context.EnableConcurrentExecution();
        }
    }
#pragma warning restore RS1036, RS1038, RS1041

    private static XElement ReadPackageMetadata(PackedPackage package)
    {
        using var zip = ZipFile.OpenRead(package.PackagePath);
        return ReadPackageMetadata(zip);
    }

    private static XElement ReadPackageMetadata(ZipArchive zip)
    {
        var nuspec = Assert.Single(zip.Entries,
            entry => entry.FullName.EndsWith(".nuspec", StringComparison.OrdinalIgnoreCase));
        using var stream = nuspec.Open();
        var document = XDocument.Load(stream);
        var root = document.Root;
        var metadata = root?.Element(root.Name.Namespace + "metadata");
        Assert.NotNull(metadata);
        return metadata;
    }

    private static void TryMoveToTrash(string path)
    {
        try
        {
            MoveToTrash(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"Could not clean up '{path}': {exception.Message}");
        }
    }

    private static void MoveToTrash(string path)
    {
        if (!File.Exists(path) && !Directory.Exists(path))
        {
            return;
        }

        var candidates = new List<string>();
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrWhiteSpace(profile))
        {
            candidates.Add(Path.Combine(profile, ".Trash"));
        }

        candidates.Add(Path.Combine(Path.GetTempPath(), "sla-trash-" + Guid.NewGuid().ToString("N")));
        Exception? lastError = null;
        foreach (var trashDirectory in candidates)
        {
            try
            {
                Directory.CreateDirectory(trashDirectory);
                var destination = Path.Combine(
                    trashDirectory,
                    Path.GetFileName(path) + "-" + Guid.NewGuid().ToString("N"));
                if (Directory.Exists(path))
                {
                    Directory.Move(path, destination);
                }
                else
                {
                    File.Move(path, destination);
                }

                return;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                lastError = exception;
            }
        }

        throw new IOException($"Could not move temporary path to recoverable trash: {path}", lastError);
    }

    private sealed class PackedPackage : IDisposable
    {
        private readonly string _directoryPath;
        private bool _disposed;

        public PackedPackage(string directoryPath, string packagePath)
        {
            _directoryPath = directoryPath;
            PackagePath = packagePath;
        }

        public string PackagePath { get; }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            TryMoveToTrash(_directoryPath);
        }
    }

    private sealed class TemporaryDirectory : IDisposable
    {
        private bool _disposed;

        private TemporaryDirectory(string directoryPath)
        {
            DirectoryPath = directoryPath;
        }

        public string DirectoryPath { get; }

        public static TemporaryDirectory Create(string prefix)
        {
            var directory = Path.Combine(Path.GetTempPath(), prefix + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            return new TemporaryDirectory(directory);
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            TryMoveToTrash(DirectoryPath);
        }
    }

    private static string FindRepoRoot()
    {
        var dir = AppContext.BaseDirectory;
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir, "Alexaka1.Analyzers.StructuredLogging.slnx")) ||
                File.Exists(Path.Combine(dir, "pack", "Alexaka1.Analyzers.StructuredLogging", "Package.csproj")))
            {
                return dir;
            }

            dir = Directory.GetParent(dir)?.FullName;
        }

        throw new DirectoryNotFoundException("Could not locate repository root.");
    }
}
