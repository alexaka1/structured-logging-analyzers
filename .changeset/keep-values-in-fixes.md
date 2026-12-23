---
"Alexaka1.Analyzers.StructuredLogging": patch
---

Stop more code fixes from breaking code or changing log output:

- `AASL0005` is no longer moved ahead of a call that can change it or another logged value, and no longer drops extra Serilog values.
- `AASL0007` and `AASL0003` keep the closing parenthesis, comments, and `#pragma` lines after the template or value in place.
- `AASL0007`, `AASL0008`, and `AASL0005` no longer mistake other parameters of your own logging methods for template values, such as `eventId` in `Audit(string template, int eventId, params object[] values)`.
- `AASL0008` and `AASL0009` renames in `[LoggerMessage]` always keep the same parameter.
- `AASL0003`, `AASL0005`, and `AASL0007` offer no fix while the arguments contain syntax errors, and `AASL0010` ignores names with a missing closing quote.

`AASL0001` no longer reports lambdas.
