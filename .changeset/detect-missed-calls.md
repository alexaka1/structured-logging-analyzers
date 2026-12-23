---
"Alexaka1.Analyzers.StructuredLogging": minor
---

Find logging mistakes that were silently missed. **Expect new warnings**, mainly in NLog projects:

- `AASL0007` and `AASL0011` now check NLog calls without values, such as `logger.Info($"User {id}")` and `logger.Error(ex, $"...")`.
- All template rules now check NLog calls with a single string, number, or object value where NLog has no template attribute, such as `logger.Info("User {name}", name)` in NLog 4.
- `AASL0007` reports `logger.BeginScope($"Order {id}")`.
- `AASL0005` reports exceptions inside explicit arrays, such as `new object[] { id, ex }`.
- `AASL0005` finds exception overloads that your logging class inherits from its base class.
- `AASL0003` and `AASL0010` check Serilog `ForContext("name", value)`.
- `AASL0002` and `AASL0003` report dictionaries and key-value pairs with complex values. Anonymous objects stored in a variable report `AASL0001`.
- `AASL0004` reports `ILogger<Repo<int>>` inside `Repo<T>`.
- A `MessageTemplateFormatMethodAttribute` on a virtual method also applies to its overrides.
