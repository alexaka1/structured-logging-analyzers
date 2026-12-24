---
"Alexaka1.Analyzers.StructuredLogging": patch
---

**Check your own `Serilog.Log` class.** `ForContext` calls on it are now checked by `AASL0003`, `AASL0004`, and `AASL0010` when your project also references Serilog.
