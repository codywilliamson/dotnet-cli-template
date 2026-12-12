using System.Security.Cryptography;
using Starter.Features.Update;
using Starter.Shared;

namespace Starter.Tests.Update;

public class ChecksumFileTests
{
    static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    [Test]
    public async Task Verify_accepts_the_sha256sum_format_in_either_case()
    {
        using var dir = TempDir.Create();
        var bytes = "archive bytes"u8.ToArray();
        var path = dir.Write("a.zip", "archive bytes");

        ChecksumFile.Verify(path, $"{Hash(bytes)}  a.zip\n");
        ChecksumFile.Verify(path, $"{Hash(bytes).ToUpperInvariant()} *a.zip");

        await Assert.That(File.Exists(path)).IsTrue();
    }

    [Test]
    public async Task Verify_fails_on_a_different_hash()
    {
        using var dir = TempDir.Create();
        var path = dir.Write("a.zip", "archive bytes");

        var error = await Assert.That(() => ChecksumFile.Verify(path, Hash("other"u8.ToArray()) + "  a.zip")).Throws<PrefixException>();

        await Assert.That(error!.ExitCode).IsEqualTo(ExitCode.Failed);
        await Assert.That(error.Message).Contains("checksum");
    }

    [Test]
    [Arguments("")]
    [Arguments("\n")]
    [Arguments("not a hash  a.zip")]
    [Arguments("abc123  a.zip")]
    public async Task Verify_fails_closed_when_the_checksum_file_is_empty_or_malformed(string text)
    {
        using var dir = TempDir.Create();
        var path = dir.Write("a.zip", "archive bytes");

        var error = await Assert.That(() => ChecksumFile.Verify(path, text)).Throws<PrefixException>();

        await Assert.That(error!.Message).Contains("checksum");
    }
}
