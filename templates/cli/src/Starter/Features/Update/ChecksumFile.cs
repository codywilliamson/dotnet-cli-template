using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Starter.Shared;

namespace Starter.Features.Update;

// checks an archive against the text of its .sha256 file (`<hex>  <name>`, as sha256sum writes it). fails closed
static partial class ChecksumFile
{
    public static void Verify(string archivePath, string checksumText)
    {
        var match = HashLine().Match(checksumText.Trim());
        if (!match.Success)
        {
            throw new PrefixException("the release checksum file is empty or malformed, refusing to install", Manual());
        }

        using var stream = File.OpenRead(archivePath);
        var actual = Convert.ToHexStringLower(SHA256.HashData(stream));
        if (!string.Equals(actual, match.Groups[1].Value, StringComparison.OrdinalIgnoreCase))
        {
            throw new PrefixException("the download does not match its sha256 checksum, refusing to install", Manual());
        }
    }

    static string Manual() => "try: download it by hand from https://github.com/codywilliamson/starter/releases/latest";

    [GeneratedRegex(@"^([0-9a-fA-F]{64})(?:\s|$)")]
    private static partial Regex HashLine();
}
