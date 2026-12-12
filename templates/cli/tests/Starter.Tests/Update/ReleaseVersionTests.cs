using Starter.Features.Update;

namespace Starter.Tests.Update;

public class ReleaseVersionTests
{
    [Test]
    [Arguments("v1.5.2", "1.5.2")]
    [Arguments("1.5.1", "1.5.1")]
    [Arguments("1.5.1+abc123", "1.5.1")]
    [Arguments("v2.0.0-rc.1", "2.0.0")]
    public async Task Parse_reads_tags_and_informational_versions(string text, string expected)
    {
        var version = ReleaseVersion.Parse(text);

        await Assert.That(version?.ToString()).IsEqualTo(expected);
    }

    [Test]
    [Arguments("")]
    [Arguments("latest")]
    [Arguments("1.5")]
    [Arguments("1.x.3")]
    [Arguments("-1.0.0")]
    public async Task Parse_returns_null_for_anything_else(string text)
    {
        await Assert.That(ReleaseVersion.Parse(text)).IsNull();
    }

    [Test]
    [Arguments("1.5.2", "1.5.1", true)]
    [Arguments("1.10.0", "1.9.9", true)]
    [Arguments("2.0.0", "1.99.99", true)]
    [Arguments("1.5.1", "1.5.1", false)]
    [Arguments("1.5.0", "1.5.1", false)]
    public async Task IsNewerThan_compares_numbers_not_text(string latest, string current, bool expected)
    {
        await Assert.That(ReleaseVersion.Parse(latest)!.Value.IsNewerThan(ReleaseVersion.Parse(current)!.Value)).IsEqualTo(expected);
    }
}
