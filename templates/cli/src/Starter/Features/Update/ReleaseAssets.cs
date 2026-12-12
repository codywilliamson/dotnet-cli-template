using System.Net;

namespace Starter.Features.Update;

// names and urls that come out of the publish workflow's archive step
static class ReleaseAssets
{
    const string ZIP = ".zip";
    const string TAR_GZ = ".tar.gz";
    const string CHECKSUM_SUFFIX = ".sha256";

    static readonly Dictionary<string, string> ExtensionByRid = new()
    {
        ["win-x64"] = ZIP,
        ["linux-x64"] = TAR_GZ,
        ["osx-arm64"] = TAR_GZ,
    };

    public static string? ArchiveName(string rid, ReleaseVersion version) =>
        ExtensionByRid.TryGetValue(rid, out var extension) ? $"starter-{version}-{rid}{extension}" : null;

    public static string ChecksumName(string archiveName) => archiveName + CHECKSUM_SUFFIX;

    // the hosts github serves the api, the release page and its asset cdn from
    static readonly string[] GithubHosts = ["api.github.com", "github.com", "objects.githubusercontent.com", "release-assets.githubusercontent.com"];

    // https to a github host only. the test seam (STARTER_RELEASES_URL set) swaps that for plain http to a loopback address, and nothing else
    public static bool IsAllowedUrl(string url, bool testSeam)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.UserInfo.Length > 0)
        {
            return false;
        }

        if (testSeam)
        {
            return uri.Scheme == Uri.UriSchemeHttp && IPAddress.TryParse(uri.IdnHost, out var ip) && IPAddress.IsLoopback(ip);
        }

        return uri.Scheme == Uri.UriSchemeHttps && Array.Exists(GithubHosts, host => host.Equals(uri.IdnHost, StringComparison.OrdinalIgnoreCase));
    }
}
