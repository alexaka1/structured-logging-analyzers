using Alexaka1.Analyzers.StructuredLogging.Tests.Infrastructure;

using Xunit;

namespace Alexaka1.Analyzers.StructuredLogging.Tests.Rules;

public sealed class DescriptorTests
{
    [Fact]
    public void Every_rule_links_to_an_existing_page() =>
        Assert.All(new StructuredLoggingAnalyzer().SupportedDiagnostics, descriptor =>
        {
            var page = $"docs/rules/{descriptor.Id}.md";
            Assert.EndsWith("/" + page, descriptor.HelpLinkUri, StringComparison.Ordinal);
            Assert.True(File.Exists(Path.Combine(NuGetPackageResolver.FindRepoRoot(), page)), page);
        });
}
