---
"Alexaka1.Analyzers.StructuredLogging": minor
---

**Require Visual Studio 2026 or the .NET 10 SDK.** Your projects can still target older frameworks.

Visual Studio 2022 and the .NET 8 and .NET 9 SDKs no longer load the analyzer. They report `CS9057`, which fails builds that use `TreatWarningsAsErrors`. Stay on 0.2 if you still use them.
