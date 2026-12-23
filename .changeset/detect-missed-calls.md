---
"Alexaka1.Analyzers.StructuredLogging": minor
---

Find logging mistakes that were silently missed. **Expect new warnings**, mainly in NLog projects:

- `AASL0007` and `AASL0011` now check NLog calls without values, such as `logger.Info($"User {id}")` and `logger.Error(ex, $"...")`.
- `AASL0007` reports `logger.BeginScope($"Order {id}")`.
- `AASL0005` reports exceptions inside explicit arrays, such as `new object[] { id, ex }`.
- `AASL0003` and `AASL0010` check Serilog `ForContext("name", value)`.
- `AASL0002` and `AASL0003` report dictionaries and nested collections of complex values. Anonymous objects stored in a variable report `AASL0001`.
- `AASL0004` reports `ILogger<Repo<int>>` inside `Repo<T>`.
- A `MessageTemplateFormatMethodAttribute` on a virtual method also applies to its overrides.
