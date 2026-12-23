---
"Alexaka1.Analyzers.StructuredLogging": patch
---

Stop recommending named holes for ZLogger 1.x, which throws a `FormatException` on them. `AASL0006`, `AASL0008`, and `AASL0009` no longer report on ZLogger calls, and `AASL0007` no longer offers a conversion there. If you applied these suggestions to ZLogger calls, change the holes back to `{0}`, `{1}`, and so on.
