using System.Formats.Tar;
using System.IO.Compression;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace Starter.Tests.Update;

// a loopback stand-in for api.github.com: the latest-release json, the archive (behind a redirect, like github's cdn) and its .sha256
public sealed class FakeRelease : IDisposable
{
    public const string NEW_EXE = "the new exe bytes";
    public const string NEW_LIB = "the new native library";
    public const string LIB_NAME = "libnative.dat";

    readonly HttpListener _listener = new();
    readonly CancellationTokenSource _stop = new();
    readonly List<string> _requests = [];
    readonly string _archiveName;
    readonly byte[] _archive;
    readonly string _checksum;
    readonly string _tag;

    FakeRelease(string tag, string archiveName, byte[] archive, string checksum, int port)
    {
        _tag = tag;
        _archiveName = archiveName;
        _archive = archive;
        _checksum = checksum;
        Port = port;
        // spelled with an escape so the template engine does not rename it along with the class prefix token
        _listener.P\u0072efixes.Add($"http://127.0.0.1:{port}/");
        try
        {
            _listener.Start();
        }
        catch
        {
            _listener.Close();
            _stop.Dispose();
            throw;
        }
        _ = Task.Run(Serve);
    }

    public int Port { get; }

    public string ArchiveName => _archiveName;

    // what STARTER_RELEASES_URL points at
    public string LatestUrl => $"http://127.0.0.1:{Port}/repos/codywilliamson/starter/releases/latest";

    public IReadOnlyList<string> Requests
    {
        get
        {
            lock (_requests)
            {
                return [.. _requests];
            }
        }
    }

    public static string ExeName => OperatingSystem.IsWindows() ? "starter.exe" : "starter";

    public static string Rid => RuntimeInformation.RuntimeIdentifier;

    public string Url(string path) => $"http://127.0.0.1:{Port}{path}";

    // tag like v99.0.0. badChecksum serves a hash of other bytes. rid picks the archive name and format (default: this machine's),
    // archive replaces the built one, to serve a crafted archive
    public static FakeRelease Start(string tag, bool badChecksum = false, string? rid = null, byte[]? archive = null)
    {
        rid ??= Rid;
        var version = tag.TrimStart('v');
        var name = $"starter-{version}-{rid}";
        var zip = rid.StartsWith("win", StringComparison.Ordinal);
        var archiveName = zip ? name + ".zip" : name + ".tar.gz";
        archive ??= BuildArchive(name, zip);
        var hash = Convert.ToHexStringLower(SHA256.HashData(badChecksum ? "something else"u8.ToArray() : archive));
        var checksum = $"{hash}  {archiveName}\n";
        // a free port can be taken (or registered with http.sys) by a parallel test before the listener starts, so try a few
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return new FakeRelease(tag, archiveName, archive, checksum, FreePort());
            }
            catch (HttpListenerException) when (attempt < PORT_ATTEMPTS)
            {
            }
        }
    }

    const int PORT_ATTEMPTS = 10;

    static int FreePort()
    {
        using var listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    static byte[] BuildArchive(string folder, bool zipFormat)
    {
        using var stage = new TempFolder();
        var root = Path.Combine(stage.Path, folder);
        Directory.CreateDirectory(root);
        File.WriteAllText(Path.Combine(root, ExeName), NEW_EXE);
        File.WriteAllText(Path.Combine(root, LIB_NAME), NEW_LIB);
        using var memory = new MemoryStream();
        if (zipFormat)
        {
            using (var zip = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
            {
                foreach (var file in Directory.GetFiles(root))
                {
                    zip.CreateEntryFromFile(file, $"{folder}/{System.IO.Path.GetFileName(file)}");
                }
            }
        }
        else
        {
            using var gzip = new GZipStream(memory, CompressionLevel.Fastest, leaveOpen: true);
            TarFile.CreateFromDirectory(stage.Path, gzip, includeBaseDirectory: false);
        }

        return memory.ToArray();
    }

    async Task Serve()
    {
        while (!_stop.IsCancellationRequested)
        {
            HttpListenerContext context;
            try
            {
                context = await _listener.GetContextAsync();
            }
            catch (Exception) when (_stop.IsCancellationRequested || !_listener.IsListening)
            {
                return;
            }

            var path = context.Request.Url!.AbsolutePath;
            lock (_requests)
            {
                _requests.Add(path);
            }

            if (path == "/slow")
            {
                _ = Task.Run(() => HoldOpen(context));
                continue;
            }

            Respond(context, path);
        }
    }

    void Respond(HttpListenerContext context, string path)
    {
        var response = context.Response;
        var download = $"/download/{_archiveName}";
        var cdn = $"/cdn/{_archiveName}";
        if (path.EndsWith("/releases/latest", StringComparison.Ordinal))
        {
            Write(response, "application/json", Encoding.UTF8.GetBytes(LatestJson()));
        }
        else if (path == download)
        {
            response.StatusCode = (int)HttpStatusCode.Found;
            response.RedirectLocation = cdn;
        }
        else if (path == cdn)
        {
            Write(response, "application/octet-stream", _archive);
        }
        else if (path == "/evil-redirect")
        {
            response.StatusCode = (int)HttpStatusCode.Found;
            response.RedirectLocation = "http://example.com/a.zip";
        }
        else if (path == "/loop")
        {
            response.StatusCode = (int)HttpStatusCode.Found;
            response.RedirectLocation = "/loop";
        }
        else if (path == "/big")
        {
            Write(response, "application/octet-stream", new byte[100]);
        }
        else if (path == download + ".sha256")
        {
            Write(response, "text/plain", Encoding.UTF8.GetBytes(_checksum));
        }
        else
        {
            response.StatusCode = (int)HttpStatusCode.NotFound;
        }

        response.Close();
    }

    // sends headers and one byte, then stalls until the server stops
    async Task HoldOpen(HttpListenerContext context)
    {
        try
        {
            context.Response.SendChunked = true;
            context.Response.OutputStream.WriteByte(1);
            context.Response.OutputStream.Flush();
            await Task.Delay(Timeout.Infinite, _stop.Token);
        }
        catch (Exception)
        {
            // the client gave up or the server stopped
        }
    }

    string LatestJson()
    {
        var url = $"http://127.0.0.1:{Port}/download/{_archiveName}";
        return $$"""
            {"tag_name":"{{_tag}}","name":"{{_tag}}","assets":[
            {"name":"{{_archiveName}}","browser_download_url":"{{url}}","size":{{_archive.Length}}},
            {"name":"{{_archiveName}}.sha256","browser_download_url":"{{url}}.sha256","size":{{_checksum.Length}}}]}
            """;
    }

    static void Write(HttpListenerResponse response, string contentType, byte[] body)
    {
        response.ContentType = contentType;
        response.ContentLength64 = body.Length;
        response.OutputStream.Write(body);
    }

    public void Dispose()
    {
        _stop.Cancel();
        _listener.Close();
        _stop.Dispose();
    }

    sealed class TempFolder : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "starter-e2e-archive-" + Guid.NewGuid().ToString("N"));

        public TempFolder() => Directory.CreateDirectory(Path);

        public void Dispose() => Directory.Delete(Path, recursive: true);
    }
}
