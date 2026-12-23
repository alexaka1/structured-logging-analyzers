# Supported IDE and compiler policy

This is the host contract for `Alexaka1.Analyzers.StructuredLogging`. Logging-library
version coverage is exercised by
[PackageVersionMatrixTests.cs](../test/Alexaka1.Analyzers.StructuredLogging.Tests/Frameworks/PackageVersionMatrixTests.cs)
and [LatestStablePackageTests.cs](../test/Alexaka1.Analyzers.StructuredLogging.Tests/Frameworks/LatestStablePackageTests.cs).
Analyzer allocation, telemetry, and concurrency gates live in
[performance-policy.md](performance-policy.md).

## Compile-time API floor

Production packages pin:

| Package | Role | Pin |
|---|---|---|
| `Microsoft.CodeAnalysis.CSharp` | Analyzer compile-time API | `5.0.0` |
| `Microsoft.CodeAnalysis.CSharp.Workspaces` | Code-fix compile-time API | `5.0.0` |
| `Microsoft.CodeAnalysis.Analyzers` | RS* rules while building this repo | `3.x` (`<4`) |

Microsoft’s [Roslyn version support table](https://learn.microsoft.com/visualstudio/extensibility/roslyn-version-support)
maps `Microsoft.CodeAnalysis` **5.0.0** to **Visual Studio 2026 18.0**. The first
.NET 10 SDK band, 10.0.1xx, ships the same version.

The analyzer and code-fix projects target `netstandard2.0` and compile with
`LangVersion` 12.0 (C# 12).

The pin is the oldest compiler that can load the analyzer. An older compiler skips
it and reports [CS9057](https://learn.microsoft.com/dotnet/csharp/language-reference/compiler-messages/source-generator-errors#analyzer-and-source-generator-compatibility).
A newer one loads it, so the analyzer also runs under the .NET 11 SDK. Raising the pin
does not improve the analysis, which always uses the parser of the host. It only gives
this repository newer APIs.

## Why this floor

- It covers every supported .NET SDK. .NET 8 and .NET 9 reached end of support in
  November 2026, and Microsoft
  [recommends the latest SDK](https://learn.microsoft.com/dotnet/core/releases-and-support#how-to-choose-a-release)
  even for projects that target an older runtime.
- It does not go higher, because the 10.0.1xx SDKs stay supported until November 2028
  and ship Roslyn 5.0.
- It drops the Visual Studio 2022 editor, which uses its own compiler (4.14 or older)
  regardless of the installed SDK.
- [RS1041](https://github.com/dotnet/roslyn-analyzers/blob/main/docs/rules/RS1041.md):
  compiler extensions target `netstandard2.0` so they load under both .NET
  and .NET Framework hosts.
- [RS1038](https://github.com/dotnet/roslyn-analyzers/blob/main/docs/rules/RS1038.md):
  the analyzer assembly must not reference Workspaces. Code fixes live in a
  second assembly that does.

Roslyn is **not** a consumer logging library. Do not add it to the
Serilog / NLog / MEL / ZLogger version matrix.

## Supported hosts

The package is a NuGet analyzer. It runs wherever the C# compiler loads
`analyzers/dotnet/cs` from the package, provided that host’s Roslyn is 5.0
or newer.

| Host | Floor | Notes |
|---|---|---|
| Visual Studio 2026 | 18.0 | Matches the 5.0 API pin. |
| `dotnet build` / `dotnet format` | .NET 10 SDK | CI and samples use the .NET 11 SDK. |
| Rider, C# Dev Kit, other Roslyn IDEs | Host Roslyn 5.0 or newer | Load this package as a NuGet analyzer. |

Consumer **project** TFM is independent of the analyzer TFM. Samples cover
`net11.0` (console and Blazor), `netstandard2.0`, and SDK-style `net472`.
Support for `net472` means `PackageReference`. `packages.config` install
scripts are out of scope.

Blazor `.razor` `@code` and `.razor.cs` code-behind are analyzed. See
[behavior.md](behavior.md#razor--blazor).

## Package layout (host loading)

```text
analyzers/dotnet/cs/Alexaka1.Analyzers.StructuredLogging.dll
analyzers/dotnet/cs/Alexaka1.Analyzers.StructuredLogging.CodeFixes.dll
```

No `lib/` assets. Analyzer dependencies stay `PrivateAssets="all"`. The
packed nupkg contains exactly the two expected `analyzers/dotnet/cs` files and
must not contain `Microsoft.CodeAnalysis*` or `lib/` assets. A package
consumption test restores a temporary `PackageReference` consumer from a local
feed, verifies an AASL diagnostic during `dotnet build`, and checks that the
consumer output contains neither analyzer nor Roslyn assemblies. These checks
prove compiler analyzer loading and output isolation. A metadata-level package
test also verifies that the shipped analyzer does not reference
`Microsoft.CodeAnalysis.Workspaces` or `Microsoft.CodeAnalysis.CSharp.Workspaces`,
while the shipped code-fix assembly does. It reads assembly references without
loading either assembly into the test process. These tests do not prove that an
IDE host loads the CodeFixes assembly; that requires a host-specific integration
test.

## Renovate

`renovate.json5` keeps the floor in place:

- `Microsoft.CodeAnalysis.CSharp` and `Microsoft.CodeAnalysis.CSharp.Workspaces`
  are frozen at 5.0.0.
- `Microsoft.CodeAnalysis.Analyzers` is limited to `allowedVersions: "<4"`.
  5.x is version-aligned with Roslyn and would otherwise join the grouped
  `dotnet-monorepo` update.
- Other `Microsoft.CodeAnalysis.*` major updates are disabled.

3.x minors of the Analyzers package may still ship. Changing the floor is a
documented policy change in this file, not an automerge.

## Changing the floor

1. Update this page and the pins in `Analyzer.csproj` / `CodeFixes.csproj`.
2. Update the Renovate rules in `renovate.json5`.
3. Retune [performance gates](performance-policy.md) after the SDK or Roslyn
   upgrade.
4. Rebuild samples on the new host SDK.

The .NET 11 SDK samples are the **host** smoke test for a newer compiler,
not a reason to raise the compile-time API pin.
