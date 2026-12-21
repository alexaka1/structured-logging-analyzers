# Structured Logging Analyzer Benchmarks

BenchmarkDotNet suite for measuring real steady-state analyzer execution time and memory allocations.

This complements `PackageAndPerformanceTests`: the xUnit tests act as coarse CI regression gates, while this project measures warmed steady-state performance with proper JIT tiering, `[MemoryDiagnoser]`, and isolated A/B comparisons against a baseline build.

## Suites

- **`FreshCompilationBenchmarks`** — Creates a fresh `CSharpCompilation` per invocation (reusing immutable pre-parsed syntax trees and metadata references) and calls `CompilationWithAnalyzers.GetAnalyzerDiagnosticsAsync`. Roslyn only binds what the analyzer itself queries.
- **`PreBoundCompilationBenchmarks`** — Builds declarations and symbols once in `[GlobalSetup]` (`_compilation.GetDiagnostics()`), then runs a fresh `CompilationWithAnalyzers` driver and per-tree `SemanticModel` per invocation, modeling `dotnet build` or an active IDE compilation.
- **`--telemetry`** — Measures Roslyn's `AnalyzerTelemetryInfo.ExecutionTime` (pure time inside analyzer callbacks) across warmed, order-rotated interleaved iterations for both modes.

Each suite compares:

- **`Baseline`** *(when `--baseline <dll>` or `AASL_BASELINE_ANALYZER` is provided)* — A baseline `Alexaka1.Analyzers.StructuredLogging.dll` loaded in an isolated `AssemblyLoadContext`.
- **`Current`** — The working tree's `Alexaka1.Analyzers.StructuredLogging.dll` loaded via the same `AssemblyLoadContext` path for symmetry.
- **`NoOp4Floor`** — A no-op analyzer with the exact same registration shape (1 compilation-start action, 4 syntax-node actions) to separate Roslyn driver overhead from analyzer work.

## Workloads

| Workload | Description | Expected AASL diagnostics |
|---|---|---:|
| `Unrelated_4k` | 4,000 `Console.WriteLine` calls | 0 |
| `Attributed_3k` | 3,000 `[Obsolete]` methods + 1 `[LoggerMessage]` method | 0 |
| `GenericCtors_3k` | 3,000 constructors with `List<int>`, `int?`, `IEnumerable<string>` + 1 `ILogger<Logged>` | 0 |
| `LoggerMsgConst_480` | 480 `[LoggerMessage]` partial methods using private `const` templates | 0 |
| `Logging_500_Clean` | 500 clean Serilog `Information` calls with unique named holes | 0 |
| `Logging_500_Diagnostics` | 500 mixed MEL/Serilog/NLog calls triggering `AASL0001`, `AASL0005`, `AASL0009`, `AASL0011` | 1,000 |
| `MultiFileAlias_16` | 17 files with cross-file `global using` aliases for `ILogger<T>` and `[LoggerMessage]` | 48 |

## Running

### 1. Fast verification (parity + telemetry shape)

```sh
dotnet run --project bench/Alexaka1.Analyzers.StructuredLogging.Benchmarks -c Release -- --verify
```

### 2. Benchmark current working tree

```sh
dotnet run --project bench/Alexaka1.Analyzers.StructuredLogging.Benchmarks -c Release -- --filter '*'
```

### 3. A/B benchmark against `origin/main`

Build the baseline analyzer in a temporary detached worktree, remove the worktree before measuring, then pass the baseline DLL via `--baseline`:

```sh
BASELINE_DIR="$(mktemp -d)"
git worktree add --detach "$BASELINE_DIR/src" origin/main
dotnet build "$BASELINE_DIR/src/src/Alexaka1.Analyzers.StructuredLogging/Analyzer.csproj" -c Release -o "$BASELINE_DIR/bin"
git worktree remove --force "$BASELINE_DIR/src"

# Verify assembly isolation and exact diagnostic parity first:
dotnet run --project bench/Alexaka1.Analyzers.StructuredLogging.Benchmarks -c Release -- --baseline "$BASELINE_DIR/bin/Alexaka1.Analyzers.StructuredLogging.dll" --verify

# Run BenchmarkDotNet (on a quiet machine):
dotnet run --project bench/Alexaka1.Analyzers.StructuredLogging.Benchmarks -c Release -- --baseline "$BASELINE_DIR/bin/Alexaka1.Analyzers.StructuredLogging.dll" --filter '*'

# Optional: measure warmed AnalyzerTelemetryInfo.ExecutionTime:
dotnet run --project bench/Alexaka1.Analyzers.StructuredLogging.Benchmarks -c Release -- --baseline "$BASELINE_DIR/bin/Alexaka1.Analyzers.StructuredLogging.dll" --telemetry

rm -rf "$BASELINE_DIR"
```
