---
"Alexaka1.Analyzers.StructuredLogging": patch
---

**Faster analysis of logging calls.** The biggest gain is for `Microsoft.Extensions.Logging` calls with one variable, such as `LogInformation("Order {OrderId}", orderId)`.
