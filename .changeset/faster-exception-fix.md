---
"Alexaka1.Analyzers.StructuredLogging": patch
---

**Faster `AASL0005` fix in methods with many lambdas.** The light bulb no longer slows down sharply in a long `Program.cs` with many endpoints when the misplaced exception comes after a call, as in `LogError("Failed {Name} {Error}", name.Trim(), ex)`.
