---
"Alexaka1.Analyzers.StructuredLogging": patch
---

Speed up live analysis and build execution across large projects, `[LoggerMessage]` declarations, and logging-heavy methods by filtering unrelated syntax before querying Roslyn semantics and avoiding redundant allocations on clean code. Also expand `params ReadOnlySpan<object?>` arguments on concrete NLog 6 `Logger` template-first and exception-first overloads so aligned rules such as `AASL0001`, `AASL0002`, and `AASL0005` report on expanded span calls under modern Roslyn hosts.
