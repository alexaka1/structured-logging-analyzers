---
"Alexaka1.Analyzers.StructuredLogging": patch
---

**The `AASL0005` fix keeps your tabs and line endings.** When the template had no property for the exception, the fix could replace tabs with spaces, and write an LF line break into a file with CRLF line endings.
