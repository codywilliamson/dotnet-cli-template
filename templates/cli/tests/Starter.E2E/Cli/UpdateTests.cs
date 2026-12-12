using System.Text.Json;
using Starter.E2E.Harness;
using Starter.Tests.Update;

namespace Starter.E2E.Cli;

// `starter update` on a copy of the published exe, against a loopback server that plays github.
// a fresh project is still version 0.0.0 (a dev build), so the runs that would install pass --force
public class UpdateTests
{
    const string RELEASES_URL = "STARTER_RELEASES_URL";

    sealed class Install : IDisposable
    {
        Install(string dir) => Dir = dir;

        public string Dir { get; }

        public string Exe => Path.Combine(Dir, FakeRelease.ExeName);

        public static Install Create()
        {
            var dir = Path.Combine(Path.GetTempPath(), "starter-e2e-install-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            File.Copy(NativeExe.Path, Path.Combine(dir, FakeRelease.ExeName));
            return new Install(dir);
        }

        public string[] Files() => Directory.GetFiles(Dir).Select(Path.GetFileName).Order().ToArray()!;

        public void Dispose()
        {
            try
            {
                Directory.Delete(Dir, recursive: true);
            }
            catch (IOException)
            {
                // a still-exiting process can hold the exe for a moment, the temp folder is not worth failing over
            }
        }
    }

    static async Task<CliRun> RunInstalled(Install install, FakeRelease release, bool agent, params string[] args)
    {
        var environment = new Dictionary<string, string> { [RELEASES_URL] = release.LatestUrl };
        var psi = PrefixProcess.StartInfo(args, agent, environment);
        psi.FileName = install.Exe;
        using var process = System.Diagnostics.Process.Start(psi)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        using var cts = new CancellationTokenSource(PrefixProcess.Timeout);
        await process.WaitForExitAsync(cts.Token);
        var text = await stdout;
        return new CliRun(process.ExitCode, text, System.Text.Encoding.UTF8.GetBytes(text), await stderr);
    }

    static async Task<string> CurrentVersion(Install install)
    {
        var psi = PrefixProcess.StartInfo(["--version"]);
        psi.FileName = install.Exe;
        using var process = System.Diagnostics.Process.Start(psi)!;
        var text = await process.StandardOutput.ReadToEndAsync();
        await process.WaitForExitAsync();
        return text.Trim().Split(' ')[0];
    }

    [Test]
    public async Task Update_yes_swaps_in_the_archive_files_and_keeps_old_copies()
    {
        using var install = Install.Create();
        using var release = FakeRelease.Start("v99.0.0");
        var oldSize = new FileInfo(install.Exe).Length;
        var current = await CurrentVersion(install);

        var run = await RunInstalled(install, release, agent: false, "update", "--yes", "--force", "--plain");

        await Assert.That(run.ExitCode).IsEqualTo(0);
        await Assert.That(run.Lines).IsEquivalentTo(new[] { $"update updated {current} 99.0.0" });
        await Assert.That(File.ReadAllText(install.Exe)).IsEqualTo(FakeRelease.NEW_EXE);
        await Assert.That(File.ReadAllText(Path.Combine(install.Dir, FakeRelease.LIB_NAME))).IsEqualTo(FakeRelease.NEW_LIB);
        await Assert.That(new FileInfo(install.Exe + ".old").Length).IsEqualTo(oldSize);
        await Assert.That(install.Files()).IsEquivalentTo(new[] { FakeRelease.ExeName, FakeRelease.ExeName + ".old", FakeRelease.LIB_NAME }.Order());
        await Assert.That(run.Stderr).Contains("a running starter keeps the old version");
        await Assert.That(release.Requests.Any(r => r.StartsWith("/cdn/", StringComparison.Ordinal))).IsTrue();
    }

    [Test]
    public async Task Update_check_reports_current_and_latest_without_downloading()
    {
        using var install = Install.Create();
        using var release = FakeRelease.Start("v99.0.0");
        var current = await CurrentVersion(install);

        var run = await RunInstalled(install, release, agent: false, "update", "--check", "--plain");

        await Assert.That(run.ExitCode).IsEqualTo(0);
        await Assert.That(run.Lines).IsEquivalentTo(new[] { $"update available {current} 99.0.0" });
        await Assert.That(release.Requests.Any(r => r.Contains("/download/", StringComparison.Ordinal) || r.Contains("/cdn/", StringComparison.Ordinal))).IsFalse();
        await Assert.That(install.Files()).IsEquivalentTo(new[] { FakeRelease.ExeName });
    }

    [Test]
    public async Task Update_says_up_to_date_when_latest_is_not_newer_and_exits_zero()
    {
        using var install = Install.Create();
        var current = await CurrentVersion(install);
        using var release = FakeRelease.Start("v" + current);

        var run = await RunInstalled(install, release, agent: false, "update", "--yes", "--plain");

        await Assert.That(run.ExitCode).IsEqualTo(0);
        await Assert.That(run.Lines).IsEquivalentTo(new[] { $"update up_to_date {current} {current}" });
        await Assert.That(install.Files()).IsEquivalentTo(new[] { FakeRelease.ExeName });
    }

    [Test]
    public async Task Update_in_agent_mode_without_yes_exits_two_and_names_the_flag()
    {
        using var install = Install.Create();
        using var release = FakeRelease.Start("v99.0.0");

        var run = await RunInstalled(install, release, agent: true, "update", "--force");

        await Assert.That(run.ExitCode).IsEqualTo(2);
        await Assert.That(run.Stderr).Contains("try: starter update --yes");
        await Assert.That(install.Files()).IsEquivalentTo(new[] { FakeRelease.ExeName });
    }

    [Test]
    public async Task Update_fails_closed_on_a_checksum_mismatch_and_touches_nothing()
    {
        using var install = Install.Create();
        using var release = FakeRelease.Start("v99.0.0", badChecksum: true);

        var run = await RunInstalled(install, release, agent: false, "update", "--yes", "--force", "--plain");

        await Assert.That(run.ExitCode).IsEqualTo(1);
        await Assert.That(run.Stderr).Contains("checksum");
        await Assert.That(install.Files()).IsEquivalentTo(new[] { FakeRelease.ExeName });
    }

    [Test]
    public async Task Update_json_prints_one_snake_case_object()
    {
        using var install = Install.Create();
        using var release = FakeRelease.Start("v99.0.0");
        var current = await CurrentVersion(install);

        var run = await RunInstalled(install, release, agent: false, "update", "--yes", "--force", "--json");

        await Assert.That(run.ExitCode).IsEqualTo(0);
        await Assert.That(run.Lines.Length).IsEqualTo(1);
        var json = JsonDocument.Parse(run.Lines[0]).RootElement;
        await Assert.That(json.GetProperty("status").GetString()).IsEqualTo("updated");
        await Assert.That(json.GetProperty("current").GetString()).IsEqualTo(current);
        await Assert.That(json.GetProperty("latest").GetString()).IsEqualTo("99.0.0");
        await Assert.That(json.GetProperty("files").GetInt32()).IsEqualTo(2);
        await Assert.That(json.GetProperty("asset").GetString()).StartsWith("starter-99.0.0-");
    }
}
