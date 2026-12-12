using System.Diagnostics;
using System.IO.Compression;
using Starter.Features.Update;
using Starter.Shared;

namespace Starter.Tests.Update;

public class ReleaseClientTests
{
    static ReleaseClient Client(FakeRelease release, TimeSpan? timeout = null) =>
        new(release.LatestUrl, testSeam: true, "1.0.0", timeout);

    [Test]
    public async Task A_download_over_its_byte_cap_fails_closed()
    {
        using var dir = TempDir.Create();
        using var release = FakeRelease.Start("v99.0.0");
        using var client = Client(release);

        var error = await Assert.That(async () => await client.DownloadAsync(release.Url("/big"), Path.Combine(dir.Path, "x"), maxBytes: 10, CancellationToken.None))
            .Throws<PrefixException>();

        await Assert.That(error!.Message).Contains("larger than");
    }

    [Test]
    public async Task A_download_inside_its_cap_is_written()
    {
        using var dir = TempDir.Create();
        using var release = FakeRelease.Start("v99.0.0");
        using var client = Client(release);
        var path = Path.Combine(dir.Path, "x");

        await client.DownloadAsync(release.Url("/big"), path, maxBytes: 100, CancellationToken.None);

        await Assert.That(new FileInfo(path).Length).IsEqualTo(100);
    }

    [Test]
    public async Task A_response_that_stalls_after_its_headers_times_out()
    {
        using var dir = TempDir.Create();
        using var release = FakeRelease.Start("v99.0.0");
        using var client = Client(release, TimeSpan.FromMilliseconds(500));
        var started = Stopwatch.StartNew();

        var error = await Assert.That(async () => await client.DownloadAsync(release.Url("/slow"), Path.Combine(dir.Path, "x"), maxBytes: 1000, CancellationToken.None))
            .Throws<PrefixException>();

        await Assert.That(error!.Message).Contains("timed out");
        await Assert.That(started.Elapsed).IsLessThan(TimeSpan.FromSeconds(10));
    }

    [Test]
    public async Task An_archive_that_unpacks_past_the_cap_is_refused()
    {
        using var dir = TempDir.Create();
        var zipPath = Path.Combine(dir.Path, "a.zip");
        using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
        using (var writer = new StreamWriter(zip.CreateEntry("pkg/big.bin").Open()))
        {
            writer.Write(new string('x', 1000));
        }

        var error = await Assert.That(() => ArchiveExtractor.Extract(zipPath, Path.Combine(dir.Path, "out"), maxBytes: 100)).Throws<PrefixException>();

        await Assert.That(error!.Message).Contains("unpacks to more than");
    }

    [Test]
    public async Task A_redirect_to_a_host_that_is_not_allowed_is_refused()
    {
        using var dir = TempDir.Create();
        using var release = FakeRelease.Start("v99.0.0");
        using var client = Client(release);

        var error = await Assert.That(async () => await client.DownloadAsync(release.Url("/evil-redirect"), Path.Combine(dir.Path, "x"), maxBytes: 1000, CancellationToken.None))
            .Throws<PrefixException>();

        await Assert.That(error!.Message).Contains("refusing");
    }

    [Test]
    public async Task A_redirect_loop_stops_after_five_hops()
    {
        using var dir = TempDir.Create();
        using var release = FakeRelease.Start("v99.0.0");
        using var client = Client(release);

        var error = await Assert.That(async () => await client.DownloadAsync(release.Url("/loop"), Path.Combine(dir.Path, "x"), maxBytes: 1000, CancellationToken.None))
            .Throws<PrefixException>();

        await Assert.That(error!.Message).Contains("redirects");
        await Assert.That(release.Requests.Count(r => r == "/loop")).IsEqualTo(6);
    }

    [Test]
    public async Task A_loopback_redirect_is_followed_in_the_test_seam()
    {
        using var dir = TempDir.Create();
        using var release = FakeRelease.Start("v99.0.0");
        using var client = Client(release);
        var path = Path.Combine(dir.Path, "x");

        await client.DownloadAsync(release.Url("/download/" + release.ArchiveName + ".sha256"), path, maxBytes: 1000, CancellationToken.None);
        await client.DownloadAsync(release.Url("/download/" + release.ArchiveName), path, maxBytes: 1_000_000, CancellationToken.None);

        await Assert.That(release.Requests).Contains("/cdn/" + release.ArchiveName);
    }
}
