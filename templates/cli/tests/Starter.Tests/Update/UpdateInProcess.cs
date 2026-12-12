
namespace Starter.Tests.Update;

// runs `starter update --yes` in this process against a loopback FakeRelease, installing into a temp dir
static class UpdateInProcess
{
    public const string EXE = "starter.exe";

    public static Task<Captured> RunAsync(string installDirectory, FakeRelease release, string? rid = null, params string[] extraArgs)
    {
        var env = TestEnv.Create(stdoutRedirected: true, (RELEASES_URL, release.LatestUrl)) with
        {
            Version = "1.0.0",
            ProcessPath = Path.Combine(installDirectory, EXE),
            RuntimeId = rid ?? FakeRelease.Rid,
        };
        return InProcess.RunAsync(env, ["update", "--yes", "--plain", .. extraArgs]);
    }

    const string RELEASES_URL = "STARTER_RELEASES_URL";
}
