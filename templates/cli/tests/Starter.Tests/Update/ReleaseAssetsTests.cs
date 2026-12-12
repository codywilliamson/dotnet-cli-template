using Starter.Features.Update;

namespace Starter.Tests.Update;

public class ReleaseAssetsTests
{
    static readonly ReleaseVersion V152 = ReleaseVersion.Parse("1.5.2")!.Value;

    [Test]
    [Arguments("win-x64", "starter-1.5.2-win-x64.zip")]
    [Arguments("linux-x64", "starter-1.5.2-linux-x64.tar.gz")]
    [Arguments("osx-arm64", "starter-1.5.2-osx-arm64.tar.gz")]
    public async Task ArchiveName_matches_the_publish_workflow(string rid, string expected)
    {
        await Assert.That(ReleaseAssets.ArchiveName(rid, V152)).IsEqualTo(expected);
    }

    [Test]
    [Arguments("linux-arm64")]
    [Arguments("osx-x64")]
    [Arguments("linux-musl-x64")]
    [Arguments("win-arm64")]
    public async Task ArchiveName_is_null_for_a_rid_with_no_release(string rid)
    {
        await Assert.That(ReleaseAssets.ArchiveName(rid, V152)).IsNull();
    }

    [Test]
    public async Task ChecksumName_appends_sha256()
    {
        await Assert.That(ReleaseAssets.ChecksumName("starter-1.5.2-win-x64.zip")).IsEqualTo("starter-1.5.2-win-x64.zip.sha256");
    }

    [Test]
    [Arguments("https://api.github.com/repos/codywilliamson/starter/releases/latest", true)]
    [Arguments("https://github.com/codywilliamson/starter/releases/download/v1/a.zip", true)]
    [Arguments("https://objects.githubusercontent.com/x/a.zip", true)]
    [Arguments("https://release-assets.githubusercontent.com/x/a.zip", true)]
    [Arguments("https://evil.example.com/a.zip", false)]
    [Arguments("https://github.com.evil.example.com/a.zip", false)]
    [Arguments("https://user@evil.example.com/a.zip", false)]
    [Arguments("http://github.com/x/a.zip", false)]
    [Arguments("http://127.0.0.1:5000/a.zip", false)]
    [Arguments("not a url", false)]
    public async Task IsAllowedUrl_pins_https_to_github_hosts(string url, bool expected)
    {
        await Assert.That(ReleaseAssets.IsAllowedUrl(url, testSeam: false)).IsEqualTo(expected);
    }

    [Test]
    [Arguments("http://127.0.0.1:5000/a.zip", true)]
    [Arguments("http://[::1]:5000/a.zip", true)]
    [Arguments("http://example.com/a.zip", false)]
    [Arguments("https://github.com/x/a.zip", false)]
    [Arguments("https://127.0.0.1:5000/a.zip", false)]
    [Arguments("ftp://127.0.0.1/a.zip", false)]
    public async Task IsAllowedUrl_in_the_test_seam_is_loopback_http_only(string url, bool expected)
    {
        await Assert.That(ReleaseAssets.IsAllowedUrl(url, testSeam: true)).IsEqualTo(expected);
    }
}
