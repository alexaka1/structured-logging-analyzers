---
"Alexaka1.Analyzers.StructuredLogging": patch
---

**Faster `AASL0004` in the editor for large types.** Checking an `ILogger<T>` constructor parameter of another type no longer makes the compiler analyze every method that creates an object. You can notice it in a type with many such methods, or in a partial type split over several files.
