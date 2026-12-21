---
"Alexaka1.Analyzers.StructuredLogging": patch
---

Speed up live analysis and build execution across large projects, `[LoggerMessage]` declarations, and logging-heavy methods by filtering unrelated syntax before querying Roslyn semantics and avoiding redundant allocations on clean code. Reported diagnostics and code fixes are unchanged.
