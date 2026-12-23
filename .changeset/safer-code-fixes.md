---
"Alexaka1.Analyzers.StructuredLogging": patch
---

Fix cases where code fixes broke code or changed what is logged:

- `AASL0005` no longer removes the wrong hole, a line break, or the order of calls with side effects. It is now also offered when the exception is itself a call, such as `ex.GetBaseException()`.
- `AASL0007` no longer fails on `logger?.LogInformation($"...")`. It writes constant alignments as numbers, keeps comments between arguments, and is withheld when it would disconnect values that the call already passes or spread an array into separate values.
- `AASL0008` renames all holes of an NLog template together, because NLog misformats partly renamed templates.
- `AASL0009` is withheld when two properties would merge into one, when a `[LoggerMessage]` hole would stop matching its parameter, and when a name is split across literals. It now edits the right part of concatenated constants.
- `AASL0004` is withheld when the result would not compile in the same file. `AASL0006` avoids names of later holes, `AASL0010` keeps comments, and `AASL0011` handles raw strings.
