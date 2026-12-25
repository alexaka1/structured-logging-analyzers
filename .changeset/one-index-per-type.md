---
"Alexaka1.Analyzers.StructuredLogging": patch
---

**Faster builds for very large `[LoggerMessage]` classes.** The gain shows when a class has thousands of methods with private `const` templates and several of them have diagnostics.
