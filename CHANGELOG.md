# Alexaka1.Analyzers.StructuredLogging

## 0.3.2

### Patch Changes

- [#230](https://github.com/alexaka1/structured-logging-analyzers/pull/230) [`f9a3562`](https://github.com/alexaka1/structured-logging-analyzers/commit/f9a3562f16cc68ed524f287c60f2087e62409120) Thanks [@alexaka1](https://github.com/alexaka1)! - **A slow `ignored_properties_regex` costs less for `AASL0010`.** The pattern no longer runs for `PushProperty` and `ForContext` names that already follow the naming style. A match timeout on such a name can no longer turn off the pattern for the rest of the compilation.

- [#234](https://github.com/alexaka1/structured-logging-analyzers/pull/234) [`cbe1eae`](https://github.com/alexaka1/structured-logging-analyzers/commit/cbe1eaeeacd0bc68adbced268d08bed64c9192da) Thanks [@alexaka1](https://github.com/alexaka1)! - **Faster `AASL0005` fix in methods with many lambdas.** The light bulb no longer slows down sharply in a long `Program.cs` with many endpoints when the misplaced exception comes after a call, as in `LogError("Failed {Name} {Error}", name.Trim(), ex)`.

- [#231](https://github.com/alexaka1/structured-logging-analyzers/pull/231) [`c0b13fe`](https://github.com/alexaka1/structured-logging-analyzers/commit/c0b13fe23dc35c11e8dc759dc11d9eb4cef3a05e) Thanks [@alexaka1](https://github.com/alexaka1)! - **Faster Fix All for AASL0005 and AASL0007.** The gain grows with the number of fixes in one file. Fix All for AASL0005 also no longer skips some calls that it can fix, or removes an argument from a logging call inside another one.

- [#232](https://github.com/alexaka1/structured-logging-analyzers/pull/232) [`7e6b593`](https://github.com/alexaka1/structured-logging-analyzers/commit/7e6b5938260465a73af2a58d6acfb3dfd06f1dea) Thanks [@alexaka1](https://github.com/alexaka1)! - **Faster `AASL0004` in the editor for large types.** Checking an `ILogger<T>` constructor parameter of another type no longer makes the compiler analyze every method that creates an object. You can notice it in a type with many such methods, or in a partial type split over several files.

- [#235](https://github.com/alexaka1/structured-logging-analyzers/pull/235) [`936320e`](https://github.com/alexaka1/structured-logging-analyzers/commit/936320e2b21d754f7ecf3b0681434c86bfb39d66) Thanks [@alexaka1](https://github.com/alexaka1)! - **Faster Fix All for renames, trailing periods, and destructuring.** Fix All for `AASL0001`, `AASL0002`, `AASL0003`, `AASL0006`, `AASL0008`, `AASL0009`, `AASL0010`, and `AASL0011` now changes each file once. The gain grows with the number of fixes in one file; the fixed code stays the same.

- [#238](https://github.com/alexaka1/structured-logging-analyzers/pull/238) [`b82af0f`](https://github.com/alexaka1/structured-logging-analyzers/commit/b82af0f94c919d231794f96e5c9f18c95b3b23ee) Thanks [@alexaka1](https://github.com/alexaka1)! - **The `AASL0005` fix keeps your tabs and line endings.** When the template had no property for the exception, the fix could replace tabs with spaces, and write an LF line break into a file with CRLF line endings.

- [#233](https://github.com/alexaka1/structured-logging-analyzers/pull/233) [`2436701`](https://github.com/alexaka1/structured-logging-analyzers/commit/2436701f01d5bc241075b70bf6e4c04753c1dc7a) Thanks [@alexaka1](https://github.com/alexaka1)! - **Faster builds for very large `[LoggerMessage]` classes.** The gain shows when a class has thousands of methods with private `const` templates and several of them have diagnostics.

## 0.3.1

### Patch Changes

- [#221](https://github.com/alexaka1/structured-logging-analyzers/pull/221) [`2e260b2`](https://github.com/alexaka1/structured-logging-analyzers/commit/2e260b2d7e4ff8f960d1f81c5f74094393f715fd) Thanks [@alexaka1](https://github.com/alexaka1)! - **Faster analysis of logging calls.** The biggest gain is for `Microsoft.Extensions.Logging` calls with one variable, such as `LogInformation("Order {OrderId}", orderId)`.

- [#221](https://github.com/alexaka1/structured-logging-analyzers/pull/221) [`2e260b2`](https://github.com/alexaka1/structured-logging-analyzers/commit/2e260b2d7e4ff8f960d1f81c5f74094393f715fd) Thanks [@alexaka1](https://github.com/alexaka1)! - **Check more `ConditionalDebug` and `ConditionalTrace` calls on an `NLog.ILogger`.** The template rules now also run when the call passes an exception and one variable, or a whole array of values.

## 0.3.0

### Minor Changes

- [#216](https://github.com/alexaka1/structured-logging-analyzers/pull/216) [`200ec1c`](https://github.com/alexaka1/structured-logging-analyzers/commit/200ec1c3a0c528a11928a26ece8258e021219ff5) Thanks [@alexaka1](https://github.com/alexaka1)! - **Require Visual Studio 2026 or the .NET 10 SDK.** Your projects can still target older frameworks.
  
  Visual Studio 2022 and the .NET 8 and .NET 9 SDKs no longer load the analyzer. They report `CS9057`, which fails builds that use `TreatWarningsAsErrors`. Stay on 0.2 if you still use them.

### Patch Changes

- [#220](https://github.com/alexaka1/structured-logging-analyzers/pull/220) [`aaadea4`](https://github.com/alexaka1/structured-logging-analyzers/commit/aaadea40c0083553fa3eba89a38be68fbfa3ebcb) Thanks [@alexaka1](https://github.com/alexaka1)! - **Keep your line layout in the `AASL0005` fix.** When each argument is on its own line, the moved exception now gets its own line too.

- [#219](https://github.com/alexaka1/structured-logging-analyzers/pull/219) [`7111433`](https://github.com/alexaka1/structured-logging-analyzers/commit/71114336e111dba7db26ad7daae51dd621d6f69a) Thanks [@alexaka1](https://github.com/alexaka1)! - **Keep comments in the `AASL0005` fix.** Moving the exception no longer deletes `///` and `/** */` comments between arguments, or comments before a comma or around an argument name.

- [#219](https://github.com/alexaka1/structured-logging-analyzers/pull/219) [`7111433`](https://github.com/alexaka1/structured-logging-analyzers/commit/71114336e111dba7db26ad7daae51dd621d6f69a) Thanks [@alexaka1](https://github.com/alexaka1)! - **Check your own `Serilog.Log` class.** `ForContext` calls on it are now checked by `AASL0003`, `AASL0004`, and `AASL0010` when your project also references Serilog.

## 0.2.0

### Minor Changes

- [#206](https://github.com/alexaka1/structured-logging-analyzers/pull/206) [`59f7d02`](https://github.com/alexaka1/structured-logging-analyzers/commit/59f7d02329f3bf340b9d92a82f798c92c44f7a8b) Thanks [@alexaka1](https://github.com/alexaka1)! - Find logging mistakes that were silently missed. **Expect new warnings**, mainly in NLog projects:
  
  - `AASL0007` and `AASL0011` now check NLog calls without values, such as `logger.Info($"User {id}")` and `logger.Error(ex, $"...")`.
  - All template rules now check NLog calls with a single string, number, or object value where NLog has no template attribute, such as `logger.Info("User {name}", name)` in NLog 4.
  - `AASL0007` reports `logger.BeginScope($"Order {id}")`.
  - `AASL0005` reports exceptions inside explicit arrays, such as `new object[] { id, ex }`.
  - `AASL0005` finds exception overloads that your logging class inherits from its base class.
  - `AASL0003` and `AASL0010` check Serilog `ForContext("name", value)`.
  - `AASL0002` and `AASL0003` report dictionaries and key-value pairs with complex values. Anonymous objects stored in a variable report `AASL0001`.
  - `AASL0004` reports `ILogger<Repo<int>>` inside `Repo<T>`.
  - A `MessageTemplateFormatMethodAttribute` on a virtual method also applies to its overrides.

### Patch Changes

- [#214](https://github.com/alexaka1/structured-logging-analyzers/pull/214) [`25dee3e`](https://github.com/alexaka1/structured-logging-analyzers/commit/25dee3e24c072cd5ef8d70c8d2772fec8f934f0e) Thanks [@alexaka1](https://github.com/alexaka1)! - Stop more code fixes from breaking code or changing log output:
  
  - `AASL0005` is no longer moved ahead of a call that can change it or another logged value, no longer drops extra Serilog values, and no longer shifts the other arguments of your own logging methods.
  - `AASL0007` and `AASL0003` keep the closing parenthesis, comments, and `#pragma` lines after the template or value in place. `AASL0007` leaves values such as `{a < b} {c > (d)}` alone, which would not compile as arguments.
  - `AASL0007`, `AASL0008`, and `AASL0005` no longer mistake other parameters of your own logging methods for template values, such as `eventId` in `Audit(string template, int eventId, params object[] values)`.
  - `AASL0008` and `AASL0009` renames in `[LoggerMessage]` always keep the same parameter.
  - `AASL0003`, `AASL0005`, and `AASL0007` offer no fix while the arguments contain syntax errors, and `AASL0010` ignores names with a missing closing quote.
  - `[LoggerMessage]` renames leave a constant alone when a generic type also uses it as `Messages<int>.Message`.
  - `AASL0008` offers no name for an unfinished `order.`, and suggests `{UserUrlsLength}` instead of `{UserUrLsLength}` for `user.URLs.Length`.
  - Fix All for `AASL0007` converts every call in one go, and names taken from camelCase members keep their words apart, as in `{OriginFullSync}`.
  
  Remove false positives:
  
  - `AASL0001` no longer reports lambdas.
  - `AASL0002` and `AASL0003` no longer report values declared as an abstract class, such as `System.Net.EndPoint`.
  - `AASL0004` no longer reports an `ILogger<Worker>` that the type passes to `new Worker(...)`, also in another file of a partial class.
  - `AASL0005` no longer reports an exception passed to a separate `Exception` parameter of your own logging method, when that method ends with `params`.
  - `AASL0009` no longer reports the exception of a generic `[LoggerMessage]` method, such as `Failed<T>(ILogger logger, T ex) where T : Exception`.
  - `AASL0007` no longer reports a logged value while another argument of the call does not compile.

## 0.1.2

### Patch Changes

- [#205](https://github.com/alexaka1/structured-logging-analyzers/pull/205) [`430dcf2`](https://github.com/alexaka1/structured-logging-analyzers/commit/430dcf285b500d84308c7a3cbf41888982a82ccc) Thanks [@alexaka1](https://github.com/alexaka1)! - Remove false positives and match values to the right holes:
  
  - `AASL0004` accepts type parameters, `new Worker(Log.ForContext<Worker>())`, and additional loggers next to a correct one.
  - `AASL0007` accepts `null`, `string.Empty`, and wrappers that forward their own template parameter.
  - `AASL0002` accepts nested collections of simple values, reflection members, and delegates. It now also finds complex values in nested collections, such as `List<IEnumerable<User>>`.
  - `AASL0011` accepts an ellipsis split across literals.
  - `AASL0009` suggests `Urls` for `URLs` and no longer suggests names that it would report again.
  - Values are matched to the right hole when a Serilog template contains text such as `{Not A Hole}`, and text such as `{"id": {Id}}` is no longer treated as a hole.
  - `{user-id}` is recognized as a hole on Microsoft.Extensions.Logging and NLog calls, so later values are matched correctly and `AASL0009` checks the name.
  - A string literal containing `<auto-generated` no longer turns off analysis for the file.

- [#205](https://github.com/alexaka1/structured-logging-analyzers/pull/205) [`430dcf2`](https://github.com/alexaka1/structured-logging-analyzers/commit/430dcf285b500d84308c7a3cbf41888982a82ccc) Thanks [@alexaka1](https://github.com/alexaka1)! - Fix cases where code fixes broke code or changed what is logged:
  
  - `AASL0005` no longer removes the wrong hole, a line break, or the order of calls with side effects. It is now also offered when the exception is itself a call, such as `ex.GetBaseException()`.
  - `AASL0007` no longer fails on `logger?.LogInformation($"...")`. It writes constant alignments as numbers, keeps comments between arguments, and is withheld when it would disconnect values that the call already passes or spread an array into separate values.
  - `AASL0008` renames all holes of an NLog template together, because NLog misformats partly renamed templates.
  - `AASL0009` is withheld when two properties would merge into one, when a `[LoggerMessage]` hole would stop matching its parameter, and when a name is split across literals. It now edits the right part of concatenated constants.
  - `AASL0004` is withheld when the result would not compile in the same file. `AASL0006` avoids names of later holes, `AASL0010` keeps comments, and `AASL0011` handles raw strings.

- [#205](https://github.com/alexaka1/structured-logging-analyzers/pull/205) [`430dcf2`](https://github.com/alexaka1/structured-logging-analyzers/commit/430dcf285b500d84308c7a3cbf41888982a82ccc) Thanks [@alexaka1](https://github.com/alexaka1)! - Stop recommending named holes for ZLogger 1.x, which throws a `FormatException` on them. `AASL0006`, `AASL0008`, and `AASL0009` no longer report on ZLogger calls, and `AASL0007` no longer offers a conversion there. If you applied these suggestions to ZLogger calls, change the holes back to `{0}`, `{1}`, and so on.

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
