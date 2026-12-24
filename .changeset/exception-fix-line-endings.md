---
"Alexaka1.Analyzers.StructuredLogging": patch
---

**The AASL0005 fix keeps `CRLF` line endings.** It could write `LF` into a `CRLF` file when the template had no placeholder to remove.
