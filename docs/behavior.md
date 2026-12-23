# Behavior specification

This document specifies how the analyzers, parser, literal mapping, fixes,
and configuration behave.

Diagnostic prefix: `AASL` (`Alexaka1.Analyzers.StructuredLogging`).
Package ID: `Alexaka1.Analyzers.StructuredLogging`.
Host and compiler floors: [ide-compiler-policy.md](ide-compiler-policy.md).
Allocation and concurrency gates: [performance-policy.md](performance-policy.md).

## Default diagnostic severities

| Rule | Default severity |
|---|---|
| [AASL0001](rules/AASL0001.md) Anonymous objects must be destructured | Warning |
| [AASL0002](rules/AASL0002.md) Complex objects should be destructured | Info (suggestion) |
| [AASL0003](rules/AASL0003.md) Complex objects in log context should be destructured | Info (suggestion) |
| [AASL0004](rules/AASL0004.md) Contextual logger mismatch | Warning |
| [AASL0005](rules/AASL0005.md) Exception passed as a template argument | Warning |
| [AASL0006](rules/AASL0006.md) Duplicate template properties | Warning |
| [AASL0007](rules/AASL0007.md) Template is not a compile-time constant | Warning |
| [AASL0008](rules/AASL0008.md) Positional properties | Info (suggestion) |
| [AASL0009](rules/AASL0009.md) Template property naming | Info (suggestion) |
| [AASL0010](rules/AASL0010.md) Context property naming | Info (suggestion) |
| [AASL0011](rules/AASL0011.md) Trailing period | Info (suggestion) |
| [AASL0012](rules/AASL0012.md) Generated logging cannot use Semantic Conventions property names | Info (suggestion) |

Rules that catch runtime bugs stay Warning: lost exception data, misaligned
properties, non-constant templates, incorrect `SourceContext`, and anonymous
objects logged through `ToString()`. Destructuring heuristics and conventions
such as naming, trailing periods, and positional holes report as Info so that
installing the package does not fail a `TreatWarningsAsErrors` build over style.
All rules remain enabled by default; none defaults to Error or Hidden.

Override any default with `.editorconfig` using
`dotnet_diagnostic.<id>.severity`. For example, restore a warning for positional
properties with `dotnet_diagnostic.AASL0008.severity = warning`.

In `dotnet build`, severities in `.editorconfig` do not apply to diagnostics in
`.razor` files. Set them in a `.globalconfig` file (`is_global = true`) instead,
or turn a rule off with `NoWarn`. The naming options work from `.editorconfig`.

## Package consumption

The NuGet package is analyzer-only. It contains exactly the analyzer and
CodeFixes assemblies under `analyzers/dotnet/cs`, no `lib/` assets, no Roslyn
assemblies, and no package dependencies. A real `PackageReference` consumer
restored from a local package feed must load the analyzer during `dotnet build`
and must not copy either analyzer or Roslyn assemblies to application output.
This compiler check does not emulate an IDE CodeFixes host.

## Invocation registration

The invocation analyzer runs when the compilation references a supported
logging library or declares any type named
`MessageTemplateFormatMethodAttribute`. The attribute may be declared in any
namespace. If it exists only in a referenced assembly and the compilation
does not reference a supported logging library, attributed wrappers are not
analyzed.

## Configuration

```editorconfig
[*.cs]
dotnet_diagnostic.AASL0001.severity = warning

dotnet_code_quality.AASL.property_naming = pascal_case
dotnet_code_quality.AASL.ignored_properties_regex =
```

`dotnet_code_quality.AASL.property_naming` values:

- `pascal_case` (default)
- `camel_case`
- `snake_case`
- `elastic_naming`
- `semantic_conventions` (alias `semconv`)

The same options can be scoped to `AASL0009` or `AASL0010`, for example
`dotnet_code_quality.AASL0009.property_naming`. A rule-scoped key applies
only to that diagnostic and wins when set. The prefix-level key applies to
each rule that has no valid rule-scoped value. Invalid values are ignored and
fall through to the next level.

Invalid configuration does not make analyzers throw.

Rule-scoped naming and ignored-property keys take precedence over
prefix-level keys. An invalid value falls through to the next level, then
to the built-in default. Earlier versions incorrectly let a valid prefix-level
key override a valid rule-scoped key.

## Argument mapping

Template properties are paired with arguments using semantic parameter
binding (named, optional, `params`, and reordered arguments), including
parenthesized and null-suppressed (`!`) argument expressions.

This includes named and reordered arguments to
`Serilog.Context.LogContext.PushProperty`; its `name`, `value`, and
`destructureObjects` parameters are identified by parameter name. Microsoft
`ILogger` extension methods are also bound by their reduced or static form,
so exception placement is checked consistently for both
`logger.LogError(template, value)` and
`LoggerExtensions.LogError(logger, template, value)`.

Serilog `ForContext(string propertyName, object value, bool
destructureObjects)`, on loggers and on `Log`, is checked by AASL0003 and
AASL0010 in the same way as `PushProperty`.

NLog does not annotate the overloads without values with
`[MessageTemplateFormatMethod]`, nor some that take a single value, such as
`Logger.Info(string message, int argument)` in NLog 4. Overloads with a
`string message` parameter are therefore recognized by name on `Logger`,
`ILogger`, `ILoggerBase`, `ILoggerExtensions`, and `LogEventBuilder`, so
`logger.Info($"User {id}")` reports AASL0007. The obsolete
`(string message, Exception exception)` overloads are not, and neither are
overloads with values in NLog before 4.5, which has no message templates. NLog
prints the holes of a message without values verbatim, so the rules about holes
do not apply to it. An attribute on a virtual method also applies to its
overrides.

In a method that ends with a `params` parameter, parameters between the template
and `params` are template values only when their type is `object` or a type
parameter. In `Audit(string template, int eventId, params object[] values)`,
`eventId` is not one. Caller-info parameters, such as
`[CallerMemberName] string caller = ""`, never are.

When overload resolution fails in half-written code, candidate methods are
only used when their bound template expression is clearly a string. This
keeps diagnostics on a recognizable string template without treating an
unresolved value argument as the template. A candidate is also skipped when an
argument before the template cannot convert to its parameter, so the template of
`LogInformation("User {Name} {Count}", name, unresolved)` is not taken for an
`EventId`.

Explicit `params` arrays are unpacked when their elements are available in
source, including C# collection expressions without spread elements. Expanded
`params` collections, including C# 13 `params ReadOnlySpan<object?>` overloads
such as concrete NLog 6 `Logger` template-first and exception-first calls, are
also unpacked when arguments are passed in expanded form (both positional and
named-in-position fixed parameters, including single-value expanded calls),
while an explicit span variable is kept unexpanded. Each element is paired with
its template hole.

ZLogger 1.x value overloads name the template parameter `format`, while
zero-value overloads name it `message`. Both forms receive template rules
when the selected parameter is a string. ZLogger 1.x accepts only numeric
holes and throws on named ones, so the rules about holes (AASL0001, AASL0002,
AASL0006, AASL0008, and AASL0009) do not apply to ZLogger calls. AASL0005,
AASL0007, and AASL0011 do.

## Mixed templates

Templates that mix positional and named holes are treated as named
templates. `AASL0008` is not reported for mixed templates. Names that Serilog
prints as text do not count, so `{Hello World} {0}` is still positional there.

## Non-constant templates

Most template-parsing rules skip dynamic templates. Exception placement
(`AASL0005`) still runs. The analyzer does not return early after `AASL0007`.

A constant `null` and `string.Empty` are not dynamic templates. A method
marked with `MessageTemplateFormatMethodAttribute` may forward its own template
parameter: its callers are checked instead. This does not apply when the method
assigns to that parameter.

## Exception placement

An exception bound to a parameter before the template (the dedicated
exception slot) does not suppress [AASL0005](rules/AASL0005.md)
for later exceptions that are still template arguments, including when
named arguments put `messageTemplate` before `exception`.

"Before" and "after" refer to parameter binding, not source argument order.
Named and reordered arguments therefore behave like their positional forms.
Type parameters constrained to `Exception` are treated as exception types.
Exceptions written inside an explicit `params` array or collection expression
are reported at the element, without a fix.

## Complex-type classification

An argument needs destructuring when walking its class hierarchy does not
find an override of `Object.ToString()`, with these exceptions:

- `object` itself
- predefined numeric types
- `string`
- `Guid`
- nullable types unwrap to the underlying type
- arrays and generic enumerables inspect the element type, including nested
  collections
- `Dictionary<TKey,TValue>` and `KeyValuePair<TKey,TValue>` inspect both type
  arguments, which also covers other dictionary types
- reflection members and delegates, which Serilog logs as scalars
- interfaces, abstract classes, structs, type parameters, and error types are
  not flagged. The value behind an interface or abstract class, such as
  `System.Net.EndPoint`, has another type at runtime, which often overrides
  `ToString()`. A concrete class that derives from an abstract one is flagged.
- an anonymous object reports AASL0001 instead

## Naming

Property names are normalized as follows:

- Split on non-alphanumeric separators, camelCase and acronym boundaries,
  and a digit followed by an uppercase letter (`Utf8Bytes` is `Utf8` +
  `Bytes`). A letter followed by a digit stays in the same word. A final
  plural `s` belongs to its acronym (`UserIDs` is `User` + `IDs`).
- A name is not reported when its suggestion, or a dotted part of it, would start
  with a digit, because Serilog prints such holes as text. `SourceContext`, which Serilog
  reads itself, is always accepted as a context property name and never suggested.
- `pascal_case`: capitalize each word; remaining letters in a word are
  lowercased (`MY_IGNORED` → `MyIgnored`).
- `camel_case`: PascalCase then decapitalize the first letter.
- `snake_case`: lowercase words joined by `_`.
- `elastic_naming`: snake_case with `_` replaced by `.`.
- `semantic_conventions`: lowercase ASCII; `.` is a namespace delimiter and `_`
  joins words inside a component (`service.name`,
  `http.response.status_code`). This matches Semantic Conventions
  attribute naming. Names that already match are left unchanged.
  Otherwise existing `.` separators are kept, non-ASCII characters are
  treated as separators, and remaining ASCII words are joined with `_`
  (`MyProperty` → `my_property`). Names that cannot be rewritten to a
  valid form (for example a leading digit with no letter to start the
  name) are not reported, matching the other styles. `elastic_naming` is
  not a substitute: it would rewrite `http.response.status_code` to
  `http.response.status.code`.

Serilog before 4.2.0 prints holes with dotted names as text. Do not use
`elastic_naming` or dotted `semantic_conventions` names with those versions.
Serilog before 4.0.0 does the same for holes whose format contains a symbol
such as `$`, `°`, or `|`, as in `{Price:$0.00}`.

## Contextual loggers

Primary constructors are analyzed for contextual logger mismatches.
Serilog `ForContext<T>()` calls are checked on `Serilog.ILogger`, concrete
`Serilog.Core.Logger`, other `ILogger` implementations, and `Serilog.Log`.
Unresolved category and `ForContext<T>` type arguments are skipped until the
compiler can bind the type. Type parameters are skipped because the caller or
derived type chooses the category. Type arguments of the containing type are
compared, so `ILogger<Repo<int>>` in `Repo<T>` is a mismatch.

A logger meant for another object is not a mismatch. These are skipped:

- `ForContext<Worker>()` passed directly to `new Worker(...)`
- an `ILogger<Worker>` parameter of a type that passes an `ILogger<Worker>` to
  `new Worker(...)`
- the other `ILogger<T>` parameters of a constructor that also takes a correct
  logger

## Parser

The analyzer parses each recognized constant template once from its logical
string value. The shared result records each hole's name, raw text, logical
offsets, destructuring hint, alignment, format, and positional classification.
Independent rules inspect that result. See [PROVENANCE.md](../PROVENANCE.md) for
implementation lineage.

The parser follows the public message-template grammar for:

- Text with `{property}` holes
- `{{` / `}}` escapes
- `@` destructure and `$` stringify
- Alignment with an optional leading `-` followed by one or more digits,
  including zero and widths larger than `Int32.MaxValue`
- A non-empty format containing any character except `}`, including extra `:`
  or `,` (`{Timestamp:HH:mm:ss}`, `{Value:#,0}`). A trailing `:` means no
  format, so `{Value:}` and `{Value,10:}` remain holes. `{Bad: {Good}}` is one
  hole whose format is ` {Good`, not a nested property.
- a malformed hole is text through its closing brace; a later valid hole is
  still parsed. `{"id": {Id}}` contains no hole
- A hole is positional only when its name parses as a non-negative `Int32`.
  `{00}` is positional; `{ 0}` and `{999999999999}` are named
- all-positional vs named vs mixed classification as above

For recovery and naming diagnostics, the parser also recognizes property names
containing `.`, spaces, or non-ASCII letters. These names extend the public
grammar so rules can report and safely rewrite library-specific or invalid
names instead of treating the whole hole as text. Serilog 4.4 treats
`{Hello World}` as literal text, while Microsoft.Extensions.Logging accepts
it as a hole. AASL0009 and AASL0006 rename fixes are withheld for names containing
whitespace to preserve Serilog's logged output; the diagnostics still report.
On Serilog calls such a hole consumes no argument, so in
`{Hello World} {Id}` the first value belongs to `Id`. The same applies to names
with a dotted part that is empty or starts with a digit, such as `{9Id}` and
`{event.2fa}`.

Names containing `-`, such as `{user-id}`, are holes on
Microsoft.Extensions.Logging and NLog calls and text everywhere else. These
libraries also accept spaces around an alignment, as in `{Id, 5}`, and names
this parser does not recognize, such as `{Elapsed (ms)}`. Templates with such a
name skip the rules that match values to holes.

## Literal mapping

`LiteralSpanMapper` converts the parser's logical offsets back to exact C#
source spans for diagnostics and fixes. It maps:

- regular string literals
- verbatim string literals
- single-line and indentation-trimmed multiline raw string literals
- constant concatenations
- escaped braces, quotes, backslashes, and Unicode escapes

Interpolated strings that contain only constant text are mapped from their
runtime value. For example, `$"user {{UserId}}"` is analyzed as the template
`user {UserId}`, while the diagnostic span still points into the escaped source
text. Constant regular, verbatim, and raw interpolated text follows the same
runtime-value rule.

Diagnostics can still be reported when source text cannot be mapped exactly,
including a constant field or a concatenation containing a constant fragment.
Source-rewriting fixes are withheld in those cases; shared constants also
remain diagnostic-only unless their use is exclusive to the logging method.
For a concatenation whose unmappable final constant fragment ends in one
period, `AASL0011` points at that fragment and remains diagnostic-only.

## Fixes

| Diagnostic | Fix | Notes |
|---|---|---|
| [AASL0001](rules/AASL0001.md), [AASL0002](rules/AASL0002.md) | Insert `@` after `{` | Full for safely mappable Serilog-like invocations only (not MEL, ZLogger, or `LoggerMessage.Define` / `DefineScope`). Constant fields and concatenations with unmappable fragments keep the diagnostic but have no fix. |
| [AASL0003](rules/AASL0003.md) | Add `destructureObjects: true` | `LogContext.PushProperty` and `ForContext` with exactly two arguments; named and reordered `name` / `value` arguments are bound by parameter. |
| [AASL0004](rules/AASL0004.md) | Replace logger category with the containing type | `ILogger<T>` constructor / primary-constructor parameters and matching fields/properties in that type. `ForContext<T>()` type argument only; conditional-access calls are diagnosed, but the type-argument fix is offered for direct member-access calls. Nested types are left alone. Withheld when the change would cause a compiler error in the same file, for example in a static class or when the logger is passed to a member that needs the original type. |
| [AASL0005](rules/AASL0005.md) | Move exception before the template | Inserts the exception argument immediately before the message template (after EventId/LogLevel) and removes the aligned hole (in bound parameter order) when the template is a mappable constant. Only one adjoining space is removed with the hole, never a line break. Non-constant templates move the argument only, and only when the exception is the only value. Reduced and explicit static MEL extension calls are both supported. Not offered when another argument already binds the exception parameter, when the diagnosed exception precedes the template in source, when the moved call does not bind to an exception overload, when an aligned hole in a known constant template cannot be safely removed within a single literal token, when removing the exception argument would invalidate remaining positional holes (including mixed templates that become all-positional with mismatched indices), when crossed arguments declare or write a variable, field, or property accessed by the exception expression, when both the exception and a crossed argument call code whose order could matter, when one of them calls code or assigns something and the other reads a property, an element, a mutable field, a primary constructor parameter, or a variable that a lambda or local function assigns (reading `ex.InnerException`, calling `ex.GetBaseException()`, and creating a library exception are safe; property reads are assumed to have no side effects), when another argument would move to a different parameter, when the moved call would add a compiler error or change the type of a result that is used, when removing the only value would make the library print `{{` and `}}` as written, when a remaining array or `null` value would become the whole `params` array, when a Microsoft.Extensions.Logging or NLog template contains a name this parser does not recognize, such as `{Elapsed (ms)}`, when a mixed NLog template would then start with a positional hole, when a Serilog call has more values than holes and no named hole would remain to keep them in the event, or when the argument list contains preprocessor directives or syntax errors. |
| [AASL0006](rules/AASL0006.md) | Rename duplicate holes to unique names | Invocations only. Subsequent holes are uniquified (`{Test}` `{Test2}`), or renamed from argument identifiers when those can be derived. Leaf and qualified primary suggestions share one used-name set. Qualified names are a second action when they differ. Not offered for `[LoggerMessage]` (renaming a hole would not add a C# parameter). Holes whose names contain whitespace stay diagnostic-only because Serilog treats them as literal text and renaming them would change the logged output. |
| [AASL0008](rules/AASL0008.md) | Rename positional hole | `[LoggerMessage]` when the remaining parameters match the holes and the new name matches its parameter, ignoring case, and no earlier hole uses it. NLog templates with several holes get one action, on the first hole, that renames all of them. Invocations when the aligned argument has a derivable identifier (`order.Id` → `{Id}`). Qualified names as a second action when they differ. Not offered for literals, anonymous objects, `LoggerMessage.Define` / `DefineScope`, a params array passed as a single variable, or positional templates whose indices are not sequential from zero (`{0}`, `{1}`, …). |
| [AASL0009](rules/AASL0009.md) | Rename hole to suggested name | Full when the source map is rewriteable; also `[LoggerMessage]` attribute strings when the new name matches a template parameter, ignoring case. Withheld when the new name equals the current or suggested name of a different hole, or when the name is split across literals. Unmappable and shared-constant templates remain diagnostic-only. Holes whose names contain whitespace stay diagnostic-only because Serilog treats them as literal text and renaming them would change the logged output. |
| [AASL0010](rules/AASL0010.md) | Replace `PushProperty` or `ForContext` name | Full for a string literal `name` argument, including named/reordered calls. Constant identifiers and concatenations remain diagnostic-only. |
| [AASL0011](rules/AASL0011.md) | Remove trailing `.` | Full when the diagnostic span contains exactly the period. An emptied single-line raw string becomes `""`; no fix is offered when a quote would join its closing quotes. Unmappable and shared-constant templates remain diagnostic-only. |
| [AASL0007](rules/AASL0007.md) | Convert interpolation | Partial: deterministic leaf names; extra action uses qualified names when they differ. Escaped braces remain escaped. Constant alignments are written as numbers. No fix is offered when the text contains braces and the call already passes values, because `{{Name}}` is then a real hole at runtime; for ZLogger; when a lone array or `null` value would become the whole `params` array; when an interpolation contains comments outside its expression; when the call would bind to NLog's obsolete `(string message, Exception exception)` overload or to an overload that takes no template; when a value would bind to a parameter that is not a template value; when the argument list contains syntax errors; when an interpolation value is ref-like or a pointer, because the generated object argument would not compile, or when the logging method cannot accept the extracted values, as with `LoggerMessage.Define` / `DefineScope`. |

No code fix for [AASL0012](rules/AASL0012.md): with template naming set to
`semantic_conventions`, it reports only when a parsed, non-special named
hole's suggestion contains `.`. Keeping dotted names requires an API choice
such as `LoggerMessage.Define` or a `Log*` call; keeping `[LoggerMessage]`
requires identifier-compatible holes that match its parameters.

## Source-generated logging (`[LoggerMessage]`)

Analysis targets the attributed method and the attribute message string, not
generated implementations. The Microsoft generator marks the partial
implementation with `[GeneratedCode]`, so the analyzer inspects user syntax
trees (including those partial declarations) and skips generated files such
as `LoggerMessage.g.cs`. Copied `LoggerMessage.Define` strings in generated
output are therefore not double-reported.

Recognized forms: static partial methods, `this ILogger` extensions, instance
methods using an `ILogger` field or primary-constructor parameter, fixed and
parameterized `LogLevel`, named `Message` / constructor arguments, omitted
`Message`, named constructor arguments before a positional message, generic
methods, and `LoggerMessage.Define` / `DefineScope`. When multiple referenced
assemblies define `ILogger` or `LoggerMessageAttribute` (for example when
disambiguated via an `extern alias`), `[LoggerMessage]` methods still receive
diagnostics such as `AASL0009` and `AASL0011`.
Generic methods receive the same diagnostics. The Microsoft generator implements them
from version 11; earlier versions report
[SYSLIB1011](https://learn.microsoft.com/dotnet/fundamentals/syslib-diagnostics/syslib1011).

Placeholder-to-parameter matching is case-insensitive and ignores parameter
order. The first `ILogger`, `LogLevel`, and `Exception` parameters are
special, including a type parameter constrained to an exception; later instances are
ordinary template parameters. Format specifiers
such as `{Value:E}` remain unchanged.

| Rule | `[LoggerMessage]` / `Define` |
|---|---|
| [AASL0006](rules/AASL0006.md) duplicate properties | Apply (exact names; case-only duplicates are SYSLIB1021) |
| [AASL0008](rules/AASL0008.md) positional properties | Apply; rename fix when parameters are unambiguous |
| [AASL0009](rules/AASL0009.md) property naming | Apply |
| [AASL0011](rules/AASL0011.md) trailing period | Apply |
| [AASL0012](rules/AASL0012.md) generated logging vs Semantic Conventions | Apply to `[LoggerMessage]` when template naming is `semantic_conventions` and a parsed, non-special named hole's suggestion contains `.`. Already-dotted names report; hole-less, identifier-only suggestions, and unresolved templates do not. At most one diagnostic per method, on the attribute name. Not applied to `Define` / `DefineScope`. |
| [AASL0001](rules/AASL0001.md) / [AASL0002](rules/AASL0002.md) destructuring | **Not applied.** MEL templates do not accept Serilog `@`. |
| [AASL0004](rules/AASL0004.md) contextual logger | Still applied to the containing type / injected `ILogger<T>` |
| [AASL0007](rules/AASL0007.md) compile-time constant | Not applied to attribute arguments. Applied to `Define`/`DefineScope` when the format is not constant. |
| [AASL0005](rules/AASL0005.md) exception placement | **Not applied.** Use SYSLIB1013 and related generator diagnostics. |
| [AASL0010](rules/AASL0010.md) context properties | Not applicable |

Holes that match the first logger, level, or exception parameter are skipped
so they are not double-reported with SYSLIB1002 / 1013 / 1018.

A fix does not rewrite a `const string` message unless that constant is
private, declared on the same type and syntax tree, and referenced only by the
logging method. Non-private, shared, and cross-tree constants still produce
diagnostics; the rename and trailing-period fixes are withheld. Cross-tree
diagnostics point at each method's attribute argument instead of the constant
declaration, so document-scoped IDE analysis can display them without
duplicating a diagnostic on the declaration.
Constant attribute expressions that cannot be mapped to literal source, such
as `$"{Shared}"`, still produce diagnostics on the attribute argument. Their
rename and trailing-period fixes are withheld.

## Microsoft logging scopes

`ILogger.BeginScope` is a supported Microsoft logging entry point. Its
`messageFormat` argument receives the same named-property, positional,
trailing-period, and compile-time-constant checks as other `LoggerExtensions`
templates. `BeginScope($"Order {id}")` binds to `ILogger.BeginScope<TState>`
instead of the extension, so `AASL0007` reports interpolated and concatenated
strings there too. A string variable is not reported. Serilog-only destructuring rules do not apply to scopes.

This package recommends enabling the .NET SDK `CA*` / `SYSLIB10xx`
logging rules if they are not already on; see
`docs/microsoft-recommendations.md`.

## Razor / Blazor

Razor source-generated C# is analyzed even though the SDK marks those trees
as generated. Supported names include build-time `*_razor.g.cs` and
`*.razor.g.cs`, Visual Studio `*.razor.<hash>.ide.g.cs`, and VS Code or C# Dev
Kit `*.razor__virtual.cs`, plus the `.cshtml` equivalents.
Diagnostics from `@code` map back to the `.razor` file through `#line`
directives. Code fixes that rewrite the C# template apply to those trees
(including files with `<auto-generated/>` or `generated_code = true`); hosts
map the resulting text changes back to `.razor`. Code-behind `.razor.cs`
files are ordinary C# and are analyzed and fixed the same way as other
compilations. `LoggerMessage.g.cs` and other non-Razor-generated files are
still skipped unless `generated_code = false` opts the file back into analysis.
