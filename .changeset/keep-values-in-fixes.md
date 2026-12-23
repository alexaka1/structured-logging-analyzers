---
"Alexaka1.Analyzers.StructuredLogging": patch
---

Stop more code fixes from breaking code or changing log output:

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
