using System.Globalization;

using Xunit;

namespace Alexaka1.Analyzers.StructuredLogging.Tests.Rules;

public sealed class DescriptorTests
{
    public static TheoryData<string> Ids() =>
        new(new StructuredLoggingAnalyzer().SupportedDiagnostics.Select(d => d.Id));

    [Theory]
    [MemberData(nameof(Ids))]
    public void Every_rule_explains_itself_and_links_to_its_page(string id)
    {
        var descriptor = new StructuredLoggingAnalyzer().SupportedDiagnostics.Single(d => d.Id == id);

        Assert.NotEmpty(descriptor.Title.ToString(CultureInfo.InvariantCulture));
        Assert.NotEmpty(descriptor.MessageFormat.ToString(CultureInfo.InvariantCulture));
        Assert.EndsWith($"/docs/rules/{id}.md", descriptor.HelpLinkUri, StringComparison.Ordinal);
    }
}
