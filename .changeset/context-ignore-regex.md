---
"Alexaka1.Analyzers.StructuredLogging": patch
---

**A slow `ignored_properties_regex` costs less for `AASL0010`.** The pattern no longer runs for `PushProperty` and `ForContext` names that already follow the naming style. A match timeout on such a name can no longer turn off the pattern for the rest of the compilation.
