using Xunit;

namespace Alexaka1.Analyzers.StructuredLogging.Tests.Rules;

public sealed class DescriptorTests
{
    [Fact]
    public void Every_rule_links_to_its_page() =>
        Assert.All(new StructuredLoggingAnalyzer().SupportedDiagnostics, descriptor =>
            Assert.EndsWith($"/docs/rules/{descriptor.Id}.md", descriptor.HelpLinkUri, StringComparison.Ordinal));
}
