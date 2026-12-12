using System.Net.Http.Headers;
using System.Text.Json;
using Starter.Shared;
using Starter.Shared.Json;

namespace Starter.Features.Update;

// starter's only network code. sends a User-Agent and nothing else: no auth, no ids, no paths.
// every fetch has a whole-operation timeout and a byte cap, and fails closed when either is hit
sealed class ReleaseClient(string latestUrl, bool testSeam, string version, TimeSpan? operationTimeout = null) : IDisposable
{
    public const string DEFAULT_LATEST_URL = "https://api.github.com/repos/codywilliamson/starter/releases/latest";
    public const long MAX_RELEASE_JSON_BYTES = 1L << 20;
    public const long MAX_ARCHIVE_BYTES = 64L << 20;
    public const long MAX_CHECKSUM_BYTES = 4L << 10;
    static readonly TimeSpan DefaultTimeout = TimeSpan.FromMinutes(5);
    const int MAX_REDIRECTS = 5;
    const string MANUAL = "try: download it by hand from https://github.com/codywilliamson/starter/releases/latest";

    readonly HttpClient _http = Create(version);

    static HttpClient Create(string version)
    {
        // the timeout is ours (it covers the body too), not HttpClient's, which stops at the headers
        // redirects are followed by hand so every hop is checked against the same url rule
        var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = System.Threading.Timeout.InfiniteTimeSpan };
        http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("starter", version));
        return http;
    }

    public async Task<ReleaseInfo> LatestAsync(CancellationToken ct)
    {
        using var body = new MemoryStream();
        await FetchAsync(latestUrl, body, MAX_RELEASE_JSON_BYTES, ct);
        body.Position = 0;
        try
        {
            var release = await JsonSerializer.DeserializeAsync(body, PrefixJson.Readable.ReleaseInfo, ct);
            return release is { TagName.Length: > 0 } ? release : throw new PrefixException("the latest release has no tag", MANUAL);
        }
        catch (JsonException e)
        {
            throw new PrefixException($"could not read the latest release ({e.Message})", MANUAL);
        }
    }

    public async Task DownloadAsync(string url, string path, long maxBytes, CancellationToken ct)
    {
        await using var target = File.Create(path);
        await FetchAsync(url, target, maxBytes, ct);
    }

    async Task FetchAsync(string url, Stream target, long maxBytes, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(operationTimeout ?? DefaultTimeout);
        try
        {
            using var response = await GetFollowingRedirectsAsync(url, limit.Token);
            response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentLength > maxBytes)
            {
                throw TooLarge(url, maxBytes);
            }

            await using var source = await response.Content.ReadAsStreamAsync(limit.Token);
            var buffer = new byte[81920];
            long total = 0;
            int read;
            while ((read = await source.ReadAsync(buffer, limit.Token)) > 0)
            {
                total += read;
                if (total > maxBytes)
                {
                    throw TooLarge(url, maxBytes);
                }

                await target.WriteAsync(buffer.AsMemory(0, read), limit.Token);
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new PrefixException($"timed out fetching '{url}'", MANUAL);
        }
        catch (HttpRequestException e)
        {
            throw new PrefixException($"could not fetch '{url}' ({e.Message})", MANUAL);
        }
    }

    async Task<HttpResponseMessage> GetFollowingRedirectsAsync(string url, CancellationToken ct)
    {
        var current = url;
        for (var hops = 0; ; hops++)
        {
            Require(current);
            var response = await _http.GetAsync(current, HttpCompletionOption.ResponseHeadersRead, ct);
            if (!response.StatusCode.IsRedirect() || response.Headers.Location is not { } location)
            {
                return response;
            }

            response.Dispose();
            if (hops >= MAX_REDIRECTS)
            {
                throw new PrefixException($"too many redirects fetching '{url}'", MANUAL);
            }

            current = new Uri(new Uri(current), location).AbsoluteUri;
        }
    }

    void Require(string url)
    {
        if (!ReleaseAssets.IsAllowedUrl(url, testSeam))
        {
            throw new PrefixException($"refusing to fetch '{url}', only https from github is allowed", MANUAL);
        }
    }

    static PrefixException TooLarge(string url, long maxBytes) =>
        new($"'{url}' is larger than {maxBytes} bytes, refusing to use it", MANUAL);

    public void Dispose() => _http.Dispose();
}

static class StatusCodes
{
    public static bool IsRedirect(this System.Net.HttpStatusCode code) =>
        code is System.Net.HttpStatusCode.MovedPermanently or System.Net.HttpStatusCode.Found or System.Net.HttpStatusCode.SeeOther
            or System.Net.HttpStatusCode.TemporaryRedirect or System.Net.HttpStatusCode.PermanentRedirect;
}
