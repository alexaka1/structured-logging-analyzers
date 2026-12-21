# Alexaka1.Analyzers.StructuredLogging

## 0.1.1

### Patch Changes

- [#197](https://github.com/alexaka1/structured-logging-analyzers/pull/197) [`67310ce`](https://github.com/alexaka1/structured-logging-analyzers/commit/67310ce40208efe0d9276e2893644b6a6874aa48) Thanks [@alexaka1](https://github.com/alexaka1)! - Speed up live analysis and build execution across large projects, `[LoggerMessage]` declarations, and logging-heavy methods by filtering unrelated syntax before querying Roslyn semantics and avoiding redundant allocations on clean code. Also expand `params ReadOnlySpan<object?>` arguments on concrete NLog 6 `Logger` template-first and exception-first overloads so aligned rules such as `AASL0001`, `AASL0002`, and `AASL0005` report on expanded span calls under modern Roslyn hosts, recognize parenthesized and null-suppressed (`!`) fixed arguments consistently across positional and named/reordered calls (which can now report `AASL0005` and template diagnostics on previously skipped calls), and run `[LoggerMessage]` analysis even when multiple referenced assemblies define both `ILogger` and `LoggerMessageAttribute` (for example via an `extern alias`, which can now report `AASL0009` and `AASL0011`). `AASL0008` now withholds individual renames for reordered, repeated, or skipped positional indices, and `AASL0005` withholds exception moves that would invalidate remaining positional holes, leave an unremovable aligned hole in a constant template, fail overload resolution, or cross a conflicting local write/declaration.

## 0.1.0

### Minor Changes

- [#107](https://github.com/alexaka1/structured-logging-analyzers/pull/107) [`c442403`](https://github.com/alexaka1/structured-logging-analyzers/commit/c442403bd0713e016fc504deec1bab2df33dc6da) Thanks [@alexaka1](https://github.com/alexaka1)! - First stable release.
  
  - Twelve rules, AASL0001 to AASL0012, check structured logging across Microsoft.Extensions.Logging, Serilog, NLog, and ZLogger. ZLogger support is limited to 1.x string-template overloads; 2.x interpolated-string-handler APIs are not analyzed.
  - Checks cover destructuring, contextual logger types, exception placement, duplicate properties, constant templates, positional properties, property naming, trailing periods, and Semantic Conventions naming limitations in generated logging.
  - Analysis includes `[LoggerMessage]`, `LoggerMessage.Define` / `DefineScope`, and Blazor `.razor` `@code` blocks and `.razor.cs` code-behind.
  - AASL0001, AASL0004, AASL0005, AASL0006, and AASL0007 are warnings by default. AASL0002, AASL0003, AASL0008, AASL0009, AASL0010, AASL0011, and AASL0012 are suggestions.
  - Code fixes are available for most rules, with unsafe rewrites withheld when they could change logged output.
  - Configure `property_naming` and `ignored_properties_regex` in `.editorconfig` at the `AASL` prefix or `AASL0009` / `AASL0010` rule scope. Naming styles include `pascal_case`, `camel_case`, `snake_case`, `elastic_naming`, and `semantic_conventions` / `semconv`; valid rule-scoped settings take precedence.
  - The analyzer-only package adds no runtime assets to your application. It runs in Roslyn 4.8.0 or newer hosts, including Visual Studio 2022 17.8 and newer and `dotnet build` with a compatible SDK compiler.

## 0.1.0-preview.17

### Patch Changes

- [#108](https://github.com/alexaka1/structured-logging-analyzers/pull/108) [`4545f16`](https://github.com/alexaka1/structured-logging-analyzers/commit/4545f160147e2affd9cfd24cabc9d5c267dbf22b) Thanks [@alexaka1](https://github.com/alexaka1)! - The recommended `.editorconfig` now turns CA1727 off because it conflicts with non-PascalCase AASL0009 naming and duplicates AASL0009 under the default.

## 0.1.0-preview.16

### Patch Changes

- [#96](https://github.com/alexaka1/structured-logging-analyzers/pull/96) [`e64b8fe`](https://github.com/alexaka1/structured-logging-analyzers/commit/e64b8fe07d18941aac26b2e6688aaa37bf66ec61) Thanks [@alexaka1](https://github.com/alexaka1)! - The NuGet package now declares the MIT license expression and ships the LICENSE file.

## 0.1.0-preview.15

### Patch Changes

- [#95](https://github.com/alexaka1/structured-logging-analyzers/pull/95) [`280819b`](https://github.com/alexaka1/structured-logging-analyzers/commit/280819bc213092add0955edfe0abe3f1337898c3) Thanks [@alexaka1](https://github.com/alexaka1)! - AASL0002, AASL0003, AASL0008, AASL0009, AASL0010, AASL0011, and AASL0012 now report as suggestions instead of warnings by default. Destructuring heuristics and logging conventions no longer fail `TreatWarningsAsErrors` builds over style. Rules that catch runtime bugs remain warnings, and all rules stay enabled by default. To restore warnings for any of these rules, set `dotnet_diagnostic.<id>.severity = warning` in `.editorconfig`.

## 0.1.0-preview.14

### Patch Changes

- [#92](https://github.com/alexaka1/structured-logging-analyzers/pull/92) [`674b13d`](https://github.com/alexaka1/structured-logging-analyzers/commit/674b13d5d9249d93789592d644c071fca4fb20cc) Thanks [@alexaka1](https://github.com/alexaka1)! - Speed up analysis in projects with many attributed methods or constructors with generic parameters by comparing logging symbols instead of formatting type names. Reported diagnostics are unchanged.

- [#92](https://github.com/alexaka1/structured-logging-analyzers/pull/92) [`674b13d`](https://github.com/alexaka1/structured-logging-analyzers/commit/674b13d5d9249d93789592d644c071fca4fb20cc) Thanks [@alexaka1](https://github.com/alexaka1)! - The AASL0009 and AASL0006 rename fixes are no longer offered for template holes whose names contain whitespace. Serilog treats these holes as literal text, so renaming them would change the logged output. The diagnostics are still reported.

## 0.1.0-preview.13

### Patch Changes

- [#78](https://github.com/alexaka1/structured-logging-analyzers/pull/78) [`22e0146`](https://github.com/alexaka1/structured-logging-analyzers/commit/22e0146be0476a74a24c50069775b57f10737c2d) Thanks [@alexaka1](https://github.com/alexaka1)! - Report AASL0012 on `[LoggerMessage]` only when a named template hole's Semantic Conventions suggestion contains a dot. Hole-less messages, identifier-compatible suggestions, special parameter placeholders, and unresolved templates no longer trigger the warning. AASL0009 still checks property naming.

- [#78](https://github.com/alexaka1/structured-logging-analyzers/pull/78) [`22e0146`](https://github.com/alexaka1/structured-logging-analyzers/commit/22e0146be0476a74a24c50069775b57f10737c2d) Thanks [@alexaka1](https://github.com/alexaka1)! - Report AASL0004 for mismatched `ForContext<T>()` calls on concrete
  `Serilog.Core.Logger` and other `Serilog.ILogger` implementations, with a
  code fix to use the containing type on direct calls.
  
  Honor `generated_code = false` and `generated_code = no` so files with
  generated names or auto-generated headers can opt back into analysis.

- [#78](https://github.com/alexaka1/structured-logging-analyzers/pull/78) [`22e0146`](https://github.com/alexaka1/structured-logging-analyzers/commit/22e0146be0476a74a24c50069775b57f10737c2d) Thanks [@alexaka1](https://github.com/alexaka1)! - Withhold AASL0007 interpolation conversion when the logging method cannot accept the extracted values, including `LoggerMessage.Define`, `DefineScope`, and wrappers without a suitable overload. These calls still receive the diagnostic.
  
  Offer the AASL0010 context-property rename fix only for string literal names. Constant identifiers and concatenations still receive the diagnostic without a code action that leaves the source unchanged.

## 0.1.0-preview.12

### Patch Changes

- [#71](https://github.com/alexaka1/structured-logging-analyzers/pull/71) [`0836569`](https://github.com/alexaka1/structured-logging-analyzers/commit/0836569a9958e43b4d142f55a35e482ef6c68735) Thanks [@alexaka1](https://github.com/alexaka1)! - Preserve literal braces when converting multi-dollar raw interpolated strings, speed up `[LoggerMessage]` analysis with many private constant templates, and stop repeated ignore-regex timeouts from consuming analysis time.

- [#71](https://github.com/alexaka1/structured-logging-analyzers/pull/71) [`0836569`](https://github.com/alexaka1/structured-logging-analyzers/commit/0836569a9958e43b4d142f55a35e482ef6c68735) Thanks [@alexaka1](https://github.com/alexaka1)! - Make rule-scoped `property_naming` and `ignored_properties_regex` settings take precedence over prefix-level settings. Explicit `pascal_case` naming values are now recognized at both scopes. Invalid rule-scoped values, including malformed ignored-property regexes, fall through to valid prefix-level settings. Users who relied on a prefix-level key to override a rule-scoped key will see the rule-scoped setting applied instead.

- [#71](https://github.com/alexaka1/structured-logging-analyzers/pull/71) [`0836569`](https://github.com/alexaka1/structured-logging-analyzers/commit/0836569a9958e43b4d142f55a35e482ef6c68735) Thanks [@alexaka1](https://github.com/alexaka1)! - Withhold a template-property code fix when all deterministic numeric suffixes are already in use instead of generating a random replacement name.

## 0.1.0-preview.11

### Patch Changes

- [#66](https://github.com/alexaka1/structured-logging-analyzers/pull/66) [`8e19b17`](https://github.com/alexaka1/structured-logging-analyzers/commit/8e19b17d2c304d1bd289afe849ccd136c94c1f9f) Thanks [@alexaka1](https://github.com/alexaka1)! - Report AASL0005 when an exception is passed as a template argument even if another exception already occupies the exception slot. The move-before-template fix is not offered in that case.

- [#70](https://github.com/alexaka1/structured-logging-analyzers/pull/70) [`ddf5dc2`](https://github.com/alexaka1/structured-logging-analyzers/commit/ddf5dc2978fafc516106466ecab4052594c85ba5) Thanks [@alexaka1](https://github.com/alexaka1)! - Fix analyzer crashes, incorrect diagnostics, and an unsafe code fix for named
  exception arguments, cross-file constants, half-written calls, unresolved
  context types, explicit params arrays, collection expressions, and constant
  template tails.

- [#70](https://github.com/alexaka1/structured-logging-analyzers/pull/70) [`ddf5dc2`](https://github.com/alexaka1/structured-logging-analyzers/commit/ddf5dc2978fafc516106466ecab4052594c85ba5) Thanks [@alexaka1](https://github.com/alexaka1)! - Keep empty-format holes aligned, preserve digit-to-uppercase naming words, honor valid rule-scoped naming settings, and analyze ZLogger and LoggerMessage template forms that were previously skipped.

- [#70](https://github.com/alexaka1/structured-logging-analyzers/pull/70) [`ddf5dc2`](https://github.com/alexaka1/structured-logging-analyzers/commit/ddf5dc2978fafc516106466ecab4052594c85ba5) Thanks [@alexaka1](https://github.com/alexaka1)! - Speed up `[LoggerMessage]` analysis for private constant templates, keep cross-file diagnostics in the logging method's document, analyze Razor design-time documents, and skip syntax analysis when neither a supported logging library nor a source-declared `MessageTemplateFormatMethodAttribute` is present. Custom attributed wrappers declared in the project remain analyzed without a logging-library reference.

## 0.1.0-preview.10

### Patch Changes

- [#67](https://github.com/alexaka1/structured-logging-analyzers/pull/67) [`d79db0c`](https://github.com/alexaka1/structured-logging-analyzers/commit/d79db0c176ab63c627ee1cc7ed552cbdea997ab9) Thanks [@alexaka1](https://github.com/alexaka1)! - Improve structured-logging diagnostics and code fixes across Microsoft.Extensions.Logging and Serilog calls, including exception placement, named arguments, contextual loggers, constant interpolated templates, and logging scopes. Escaped braces keep their runtime meaning, invalid regex settings no longer interrupt analysis, and source rewrites are withheld when the original text cannot be mapped safely.

## 0.1.0-preview.9

### Patch Changes

- [#61](https://github.com/alexaka1/structured-logging-analyzers/pull/61) [`ab47e6d`](https://github.com/alexaka1/structured-logging-analyzers/commit/ab47e6dc184380f79d6948520c34ee1f4e455c1a) Thanks [@alexaka1](https://github.com/alexaka1)! - Follow the public message-template format and alignment grammar, and map diagnostics and fixes to exact spans in indentation-trimmed multiline raw strings.

## 0.1.0-preview.8

### Patch Changes

- [#49](https://github.com/alexaka1/structured-logging-analyzers/pull/49) [`f61c55f`](https://github.com/alexaka1/structured-logging-analyzers/commit/f61c55fb68dd118aa4640ad278751586147cb888) Thanks [@alexaka1](https://github.com/alexaka1)! - Document the Visual Studio 2022 17.8 / Roslyn 4.8 host floor in the package readme and add dedicated IDE/compiler and performance policy pages.

## 0.1.0-preview.7

### Patch Changes

- [#42](https://github.com/alexaka1/structured-logging-analyzers/pull/42) [`99b8a81`](https://github.com/alexaka1/structured-logging-analyzers/commit/99b8a813cca99b2aa2435acdd545482ed53da264) Thanks [@alexaka1](https://github.com/alexaka1)! - Analyze Razor source-generated C# so AASL diagnostics and code fixes apply to Blazor `.razor` `@code` blocks as well as `.razor.cs` code-behind. `LoggerMessage.g.cs` and other non-Razor-generated files remain skipped.

## 0.1.0-preview.6

### Patch Changes

- [#44](https://github.com/alexaka1/structured-logging-analyzers/pull/44) [`2501179`](https://github.com/alexaka1/structured-logging-analyzers/commit/250117977dac1d5d2ac316cdfd940263bd59339d) Thanks [@alexaka1](https://github.com/alexaka1)! - Use a version placeholder in README and NuGet install snippets so they do not need to be updated on each release.

## 0.1.0-preview.5

### Minor Changes

- [#33](https://github.com/alexaka1/structured-logging-analyzers/pull/33) [`be21792`](https://github.com/alexaka1/structured-logging-analyzers/commit/be2179282ed9b334dd32b358bff5f34b6cbe0119) Thanks [@alexaka1](https://github.com/alexaka1)! - Add a guarded AASL0008 rename for positional template holes on logging invocations, using names derived from argument expressions when an identifier can be derived. Keep AASL0003, AASL0004, AASL0005, AASL0006, and AASL0012 without code fixes.
  
  Argument mapping now expands compiler-synthesized params arrays so MEL-style `LogInformation("{0}", orderId)` can be renamed. Expansion is withheld if any params element cannot be mapped, so later holes are not renamed from the wrong argument. AASL0001/AASL0002 stay Serilog-like and still do not report on MEL, ZLogger, or `LoggerMessage.Define` / `DefineScope` (`@` is not valid there).

## 0.1.0-preview.4

### Patch Changes

- [#27](https://github.com/alexaka1/structured-logging-analyzers/pull/27) [`de137ca`](https://github.com/alexaka1/structured-logging-analyzers/commit/de137ca5ae5ff4925c6f97311583590ca8579ca7) Thanks [@alexaka1](https://github.com/alexaka1)! - Offer a qualified-name alternative for the AASL0007 interpolation conversion (including `?.` member access), share FixAll equivalence keys for rename fixes, and assert the code-fix contract (compiler errors, overload binding, idempotent FixAll).

- [#23](https://github.com/alexaka1/structured-logging-analyzers/pull/23) [`36975b8`](https://github.com/alexaka1/structured-logging-analyzers/commit/36975b86bc5b79c082ba8635faac36582e30862a) Thanks [@alexaka1](https://github.com/alexaka1)! - Recommend enabling the .NET SDK logging `CA*` rules when installing this package, if they are not already on.

## 0.1.0-preview.3

### Minor Changes

- [#14](https://github.com/alexaka1/structured-logging-analyzers/pull/14) [`2359435`](https://github.com/alexaka1/structured-logging-analyzers/commit/23594350a4ac75d31e6f3332b2cc6be0e733f664) Thanks [@alexaka1](https://github.com/alexaka1)! - Add a `semantic_conventions` property naming style for AASL0009 (template property naming) and AASL0010 (context property naming) (`service.name`, `http.response.status_code`). AASL0012 warns when `[LoggerMessage]` is used with that template naming style.

### Patch Changes

- [#12](https://github.com/alexaka1/structured-logging-analyzers/pull/12) [`ea87e7f`](https://github.com/alexaka1/structured-logging-analyzers/commit/ea87e7fa70abed152a500d051302ce24b6a85be9) Thanks [@alexaka1](https://github.com/alexaka1)! - Namespace `.editorconfig` naming options under `dotnet_code_quality.AASL`, matching the diagnostic ID prefix.

## 0.1.0-preview.2

Initial preview of the Roslyn analyzers and code fixes for structured logging.
