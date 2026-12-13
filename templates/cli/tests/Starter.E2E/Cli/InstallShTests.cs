using System.ComponentModel;
using System.Diagnostics;
using System.Formats.Tar;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Starter.E2E.Harness;
using Starter.Tests.Update;

namespace Starter.E2E.Cli;

// install.sh under /bin/sh (dash on ubuntu, bash 3.2 in posix mode on macOS) against a loopback release server.
// every run gets its own HOME and passes --no-path unless the test is about the link, so no test touches the real ~/.local
public class InstallShTests
{
    const byte ESCAPE = 0x1b;
    const string RELEASES_URL = "STARTER_RELEASES_URL";
    const string NEW_VERSION = "99.0.0";
    static readonly TimeSpan RunTimeout = TimeSpan.FromMinutes(3);
    static readonly string[] ScrubbedVariables =
    [
        "CI", "NO_COLOR", "GITHUB_TOKEN", "CLAUDECODE", "CODEX_SANDBOX", "CODEX_SANDBOX_NETWORK_DISABLED",
        "STARTER_VERSION", "STARTER_INSTALL_DIR", "STARTER_FORCE", "STARTER_NO_PATH", RELEASES_URL,
    ];

    sealed record ScriptRun(int ExitCode, byte[] StdoutBytes, byte[] StderrBytes)
    {
        public string Stdout => Encoding.UTF8.GetString(StdoutBytes);

        public string Stderr => Encoding.UTF8.GetString(StderrBytes);

        public string[] Lines => Stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        public string[] ErrLines => Stderr.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    sealed class Sandbox : IDisposable
    {
        public Sandbox()
        {
            // skips before anything touches the disk on Windows or an arch install.sh has no build for
            RequireRid();
            Root = Path.Combine(Path.GetTempPath(), "starter-e2e-installsh-" + Guid.NewGuid().ToString("N"));
        }

        public string Root { get; }

        public string Dir => Path.Combine(Root, "bin");

        public string Home => Path.Combine(Root, "home");

        public string Exe => Path.Combine(Dir, FakeRelease.ExeName);

        // an install of the published exe, as if an earlier run had put it there
        public void SeedInstall()
        {
            Directory.CreateDirectory(Dir);
            File.Copy(NativeExe.Path, Exe);
        }

        public void SeedStub(string version)
        {
            Directory.CreateDirectory(Dir);
            // closed and flushed before the chmod, so a parallel test's fork cannot exec it while it is still open for writing
            using (var stream = new FileStream(Exe, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                stream.Write(Encoding.ASCII.GetBytes(StubScript(version)));
                stream.Flush(flushToDisk: true);
            }

            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(Exe, EXECUTABLE_MODE);
            }
        }

        public string[] Files() => Directory.Exists(Dir) ? Directory.GetFiles(Dir).Select(file => Path.GetFileName(file)).Order().ToArray() : [];

        public void Dispose()
        {
            if (Directory.Exists(Root))
            {
                Directory.Delete(Root, recursive: true);
            }
        }
    }

    const UnixFileMode EXECUTABLE_MODE = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
        | UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute;

    static string ScriptPath => Path.Combine(NativeExe.RepoRoot(), "install.sh");

    // the rid install.sh picks on this machine, or a skip when it ships no build for it
    static string RequireRid()
    {
        if (OperatingSystem.IsWindows())
        {
            Skip.Test("install.sh is for Linux and macOS");
        }

        if (OperatingSystem.IsLinux() && RuntimeInformation.OSArchitecture == Architecture.X64)
        {
            return "linux-x64";
        }

        if (OperatingSystem.IsMacOS() && RuntimeInformation.OSArchitecture == Architecture.Arm64)
        {
            return "osx-arm64";
        }

        Skip.Test("install.sh ships linux-x64 and osx-arm64 builds only");
        return "";
    }

    // a stand-in exe that reports a version. cheap, and a build that cannot start is just `exit 3`
    static string StubScript(string version) => $"#!/bin/sh\necho \"{version} (stub)\"\n";

    const string BROKEN_STUB = "#!/bin/sh\nexit 3\n";

    // packed the way publish.yml packs a release: one folder with the exe, tar.gz
    static byte[] ReleaseArchive(string version, byte[] exe, bool withSymlink = false)
    {
        using var memory = new MemoryStream();
        using (var gzip = new GZipStream(memory, CompressionLevel.Fastest, leaveOpen: true))
        using (var tar = new TarWriter(gzip, TarEntryFormat.Ustar, leaveOpen: true))
        {
            var entry = new UstarTarEntry(TarEntryType.RegularFile, $"starter-{version}-{RequireRid()}/{FakeRelease.ExeName}")
            {
                Mode = EXECUTABLE_MODE,
                DataStream = new MemoryStream(exe),
            };
            tar.WriteEntry(entry);
            if (withSymlink)
            {
                tar.WriteEntry(new UstarTarEntry(TarEntryType.SymbolicLink, $"starter-{version}-{RequireRid()}/escape") { LinkName = "/etc" });
            }
        }

        return memory.ToArray();
    }

    static FakeRelease Serve(string version, bool badChecksum = false) =>
        FakeRelease.Start("v" + version, badChecksum, RequireRid(), ReleaseArchive(version, Encoding.ASCII.GetBytes(StubScript(version))));

    static FakeRelease ServeNativeExe(string version) =>
        FakeRelease.Start("v" + version, false, RequireRid(), ReleaseArchive(version, File.ReadAllBytes(NativeExe.Path)));

    static FakeRelease ServeBroken(string version) =>
        FakeRelease.Start("v" + version, false, RequireRid(), ReleaseArchive(version, Encoding.ASCII.GetBytes(BROKEN_STUB)));

    // --install-dir and --no-path first, then whatever the test adds
    static Task<ScriptRun> Install(Sandbox sandbox, FakeRelease? release, IReadOnlyDictionary<string, string>? environment, params string[] args) =>
        Run(sandbox, release, environment, null, ["--install-dir", sandbox.Dir, "--no-path", .. args]);

    static async Task<ScriptRun> Run(Sandbox sandbox, FakeRelease? release, IReadOnlyDictionary<string, string>? environment, string? scriptOnStdin, params string[] args)
    {
        RequireRid();
        var psi = scriptOnStdin is null
            ? new ProcessStartInfo("/bin/sh", [ScriptPath, .. args])
            : new ProcessStartInfo("/bin/sh", ["-s", "--", .. args]);
        psi.RedirectStandardInput = true;
        psi.RedirectStandardOutput = true;
        psi.RedirectStandardError = true;
        foreach (var name in ScrubbedVariables)
        {
            psi.Environment.Remove(name);
        }

        Directory.CreateDirectory(sandbox.Home);
        psi.Environment["HOME"] = sandbox.Home;
        if (release is not null)
        {
            psi.Environment[RELEASES_URL] = release.LatestUrl;
        }

        foreach (var (name, value) in environment ?? new Dictionary<string, string>())
        {
            psi.Environment[name] = value;
        }

        using var process = Process.Start(psi)!;
        using var stdout = new MemoryStream();
        using var stderr = new MemoryStream();
        var copyOut = process.StandardOutput.BaseStream.CopyToAsync(stdout);
        var copyErr = process.StandardError.BaseStream.CopyToAsync(stderr);
        if (scriptOnStdin is not null)
        {
            await process.StandardInput.WriteAsync(scriptOnStdin);
        }

        process.StandardInput.Close();
        using var cts = new CancellationTokenSource(RunTimeout);
        try
        {
            await process.WaitForExitAsync(cts.Token);
        }
        catch (OperationCanceledException)
        {
            // a hung install must not leave sh, curl or the stub running after the test
            process.Kill(entireProcessTree: true);
            throw;
        }

        await Task.WhenAll(copyOut, copyErr);
        return new ScriptRun(process.ExitCode, stdout.ToArray(), stderr.ToArray());
    }

    static async Task<string> ExeVersion(string exe)
    {
        var psi = new ProcessStartInfo(exe, "--version") { RedirectStandardOutput = true, RedirectStandardError = true };
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                using var process = Process.Start(psi)!;
                var text = await process.StandardOutput.ReadToEndAsync();
                await process.WaitForExitAsync();
                return text.Trim().Split(' ')[0];
            }
            catch (Win32Exception) when (attempt < 5)
            {
                // ETXTBSY: a script another test just wrote can still be open in a forked child for a moment
                await Task.Delay(100);
            }
        }
    }

    [Test]
    public async Task Fresh_install_puts_a_working_exe_in_the_dir_and_exits_zero()
    {
        using var sandbox = new Sandbox();
        using var release = ServeNativeExe(NEW_VERSION);

        var run = await Install(sandbox, release, null);

        await Assert.That(run.ExitCode).IsEqualTo(0);
        await Assert.That(sandbox.Files()).IsEquivalentTo(new[] { FakeRelease.ExeName });
        await Assert.That(await ExeVersion(sandbox.Exe)).Matches(@"^\d+\.\d+\.\d+$");
        await Assert.That(run.Lines.Any(l => l.StartsWith("ok resolve", StringComparison.Ordinal))).IsTrue();
        await Assert.That(run.Lines.Any(l => l.StartsWith("ok download", StringComparison.Ordinal) && l.Contains($"starter-{NEW_VERSION}-{RequireRid()}.tar.gz"))).IsTrue();
        await Assert.That(run.Lines.Any(l => l.StartsWith("ok verify", StringComparison.Ordinal) && l.Contains("sha256 ok"))).IsTrue();
        await Assert.That(run.Lines.Any(l => l.StartsWith("ok install", StringComparison.Ordinal))).IsTrue();
        await Assert.That(run.Lines).Contains("- path (skipped: --no-path)");
        await Assert.That(run.Lines.Any(l => l.StartsWith("ok check", StringComparison.Ordinal))).IsTrue();
        await Assert.That(run.Lines.Any(l => l.StartsWith("done: installed starter 99.0.0", StringComparison.Ordinal))).IsTrue();
        // --no-path means starter is not reachable by name, so the hint carries the full path
        await Assert.That(run.Lines.Any(l => l.StartsWith("try: ", StringComparison.Ordinal) && l.Contains(sandbox.Exe) && l.EndsWith("--help", StringComparison.Ordinal))).IsTrue();
    }

    [Test]
    public async Task Rerunning_the_same_version_changes_nothing_and_exits_zero()
    {
        using var sandbox = new Sandbox();
        sandbox.SeedInstall();
        var current = await ExeVersion(sandbox.Exe);
        using var release = ServeNativeExe(current);
        var before = File.GetLastWriteTimeUtc(sandbox.Exe);
        var length = new FileInfo(sandbox.Exe).Length;
        File.WriteAllText(sandbox.Exe + ".old", "stale leftover");
        Directory.CreateDirectory(Path.Combine(sandbox.Dir, ".starter-install-1"));

        var run = await Install(sandbox, release, null);

        await Assert.That(run.ExitCode).IsEqualTo(0);
        await Assert.That(run.Stdout).Contains($"already installed, starter {current}");
        await Assert.That(run.Lines).Contains("- download (skipped: already installed)");
        await Assert.That(File.GetLastWriteTimeUtc(sandbox.Exe)).IsEqualTo(before);
        await Assert.That(new FileInfo(sandbox.Exe).Length).IsEqualTo(length);
        await Assert.That(release.Requests.Any(r => r.Contains("/download/", StringComparison.Ordinal))).IsFalse();
        // the sweep still runs on a no-op
        await Assert.That(sandbox.Files()).IsEquivalentTo(new[] { FakeRelease.ExeName });
        await Assert.That(Directory.Exists(Path.Combine(sandbox.Dir, ".starter-install-1"))).IsFalse();
    }

    [Test]
    public async Task A_newer_version_is_installed_over_the_old_one()
    {
        using var sandbox = new Sandbox();
        sandbox.SeedInstall();
        var current = await ExeVersion(sandbox.Exe);
        using var release = Serve(NEW_VERSION);

        var run = await Install(sandbox, release, null);

        await Assert.That(run.ExitCode).IsEqualTo(0);
        await Assert.That(await ExeVersion(sandbox.Exe)).IsEqualTo(NEW_VERSION);
        await Assert.That(run.Stdout).Contains($"{current} -> {NEW_VERSION}");
        await Assert.That(run.Lines.Any(l => l.StartsWith($"done: updated starter {current} to {NEW_VERSION}", StringComparison.Ordinal))).IsTrue();
        await Assert.That(sandbox.Files()).IsEquivalentTo(new[] { FakeRelease.ExeName });
    }

    [Test]
    public async Task An_older_version_is_installed_over_a_newer_one_and_called_a_downgrade()
    {
        using var sandbox = new Sandbox();
        sandbox.SeedStub(NEW_VERSION);
        using var release = Serve("1.2.3");

        var run = await Install(sandbox, release, null);

        await Assert.That(run.ExitCode).IsEqualTo(0);
        await Assert.That(await ExeVersion(sandbox.Exe)).IsEqualTo("1.2.3");
        await Assert.That(run.Lines.Any(l => l.StartsWith($"done: downgraded starter {NEW_VERSION} to 1.2.3", StringComparison.Ordinal))).IsTrue();
        await Assert.That(sandbox.Files()).IsEquivalentTo(new[] { FakeRelease.ExeName });
    }

    [Test]
    public async Task Force_reinstalls_the_same_version()
    {
        using var sandbox = new Sandbox();
        sandbox.SeedInstall();
        var current = await ExeVersion(sandbox.Exe);
        var oldLength = new FileInfo(sandbox.Exe).Length;
        using var release = Serve(current);

        var run = await Install(sandbox, release, null, "--force");

        await Assert.That(run.ExitCode).IsEqualTo(0);
        await Assert.That(new FileInfo(sandbox.Exe).Length).IsEqualTo(Encoding.ASCII.GetByteCount(StubScript(current)));
        await Assert.That(new FileInfo(sandbox.Exe).Length).IsNotEqualTo(oldLength);
        await Assert.That(run.Stdout).Contains($"reinstalled {current}");
    }

    [Test]
    public async Task A_broken_installed_exe_is_replaced()
    {
        using var sandbox = new Sandbox();
        Directory.CreateDirectory(sandbox.Dir);
        File.WriteAllText(sandbox.Exe, "not an executable");
        using var release = Serve(NEW_VERSION);

        var run = await Install(sandbox, release, null);

        await Assert.That(run.ExitCode).IsEqualTo(0);
        await Assert.That(await ExeVersion(sandbox.Exe)).IsEqualTo(NEW_VERSION);
        await Assert.That(sandbox.Files()).IsEquivalentTo(new[] { FakeRelease.ExeName });
    }

    [Test]
    public async Task A_bad_checksum_exits_one_and_leaves_the_old_install_untouched()
    {
        using var sandbox = new Sandbox();
        sandbox.SeedInstall();
        var length = new FileInfo(sandbox.Exe).Length;
        using var release = Serve(NEW_VERSION, badChecksum: true);

        var run = await Install(sandbox, release, null);

        await Assert.That(run.ExitCode).IsEqualTo(1);
        await Assert.That(run.Stderr).Contains("sha256 mismatch");
        await Assert.That(run.Stderr).Contains("try: ");
        await Assert.That(run.Lines.Any(l => l.StartsWith("FAILED verify", StringComparison.Ordinal))).IsTrue();
        await Assert.That(new FileInfo(sandbox.Exe).Length).IsEqualTo(length);
        await Assert.That(sandbox.Files()).IsEquivalentTo(new[] { FakeRelease.ExeName });
    }

    [Test]
    public async Task A_bad_checksum_on_a_fresh_dir_installs_nothing()
    {
        using var sandbox = new Sandbox();
        using var release = Serve(NEW_VERSION, badChecksum: true);

        var run = await Install(sandbox, release, null);

        await Assert.That(run.ExitCode).IsEqualTo(1);
        await Assert.That(Directory.Exists(sandbox.Dir)).IsFalse();
    }

    [Test]
    public async Task A_failing_new_exe_restores_the_old_one_and_fails()
    {
        using var sandbox = new Sandbox();
        sandbox.SeedStub("1.0.0");
        var before = File.ReadAllText(sandbox.Exe);
        using var release = ServeBroken(NEW_VERSION);

        var run = await Install(sandbox, release, null);

        await Assert.That(run.ExitCode).IsEqualTo(1);
        await Assert.That(run.Stderr).Contains("the new exe did not run, the old one was restored");
        await Assert.That(File.ReadAllText(sandbox.Exe)).IsEqualTo(before);
        await Assert.That(await ExeVersion(sandbox.Exe)).IsEqualTo("1.0.0");
        await Assert.That(sandbox.Files()).IsEquivalentTo(new[] { FakeRelease.ExeName });
    }

    [Test]
    public async Task A_failing_new_exe_on_a_fresh_dir_leaves_nothing_behind()
    {
        using var sandbox = new Sandbox();
        using var release = ServeBroken(NEW_VERSION);

        var run = await Install(sandbox, release, null);

        await Assert.That(run.ExitCode).IsEqualTo(1);
        await Assert.That(run.Stderr).Contains("nothing was installed");
        await Assert.That(Directory.Exists(sandbox.Dir)).IsFalse();
    }

    [Test]
    public async Task An_archive_with_a_symlink_entry_is_refused_before_anything_is_installed()
    {
        using var sandbox = new Sandbox();
        using var release = FakeRelease.Start("v" + NEW_VERSION, false, RequireRid(), ReleaseArchive(NEW_VERSION, Encoding.ASCII.GetBytes(StubScript(NEW_VERSION)), withSymlink: true));

        var run = await Install(sandbox, release, null);

        await Assert.That(run.ExitCode).IsEqualTo(1);
        await Assert.That(run.Stderr).Contains("the archive has links or special files");
        await Assert.That(Directory.Exists(sandbox.Dir)).IsFalse();
    }

    [Test]
    public async Task Redirected_output_has_no_escape_bytes_on_success_or_failure()
    {
        using var sandbox = new Sandbox();
        using var good = Serve(NEW_VERSION);
        using var bad = Serve(NEW_VERSION, badChecksum: true);

        var ok = await Install(sandbox, good, null);
        var failed = await Install(sandbox, bad, null, "--force");

        await Assert.That(ok.ExitCode).IsEqualTo(0);
        await Assert.That(failed.ExitCode).IsEqualTo(1);
        foreach (var bytes in new[] { ok.StdoutBytes, ok.StderrBytes, failed.StdoutBytes, failed.StderrBytes })
        {
            await Assert.That(bytes.Contains(ESCAPE)).IsFalse();
        }
    }

    [Test]
    public async Task Agent_mode_ends_stderr_with_one_summary_line()
    {
        using var sandbox = new Sandbox();
        using var release = Serve(NEW_VERSION);

        var run = await Install(sandbox, release, new Dictionary<string, string> { ["CLAUDECODE"] = "1" });

        await Assert.That(run.ExitCode).IsEqualTo(0);
        await Assert.That(run.ErrLines).HasSingleItem();
        await Assert.That(run.ErrLines[^1]).Matches($@"^install: starter {Regex.Escape(NEW_VERSION)} -> {Regex.Escape(sandbox.Dir)}, \d+(\.\d)?m?s$");
        await Assert.That(run.Lines.Any(l => l.StartsWith("ok install", StringComparison.Ordinal))).IsTrue();
    }

    [Test]
    public async Task Agent_mode_prints_no_summary_line_on_failure()
    {
        using var sandbox = new Sandbox();
        using var release = Serve(NEW_VERSION, badChecksum: true);

        var run = await Install(sandbox, release, new Dictionary<string, string> { ["CODEX_SANDBOX"] = "seatbelt" });

        await Assert.That(run.ExitCode).IsEqualTo(1);
        await Assert.That(run.Stderr).DoesNotContain("-> ");
        await Assert.That(run.ErrLines[0]).StartsWith("install: sha256 mismatch");
    }

    [Test]
    public async Task Uninstall_removes_the_install_and_a_second_uninstall_exits_zero()
    {
        using var sandbox = new Sandbox();
        using var release = Serve(NEW_VERSION);
        await Install(sandbox, release, null);
        File.WriteAllText(sandbox.Exe + ".old", "leftover");

        var first = await Install(sandbox, null, null, "--uninstall");
        var second = await Install(sandbox, null, null, "--uninstall");

        await Assert.That(first.ExitCode).IsEqualTo(0);
        await Assert.That(first.Lines.Any(l => l.StartsWith("done: uninstalled starter", StringComparison.Ordinal))).IsTrue();
        await Assert.That(Directory.Exists(sandbox.Dir)).IsFalse();
        await Assert.That(second.ExitCode).IsEqualTo(0);
        await Assert.That(second.Lines.Any(l => l.StartsWith("done: starter was not installed", StringComparison.Ordinal))).IsTrue();
    }

    [Test]
    public async Task Uninstall_keeps_a_folder_that_holds_other_files()
    {
        using var sandbox = new Sandbox();
        sandbox.SeedInstall();
        File.WriteAllText(Path.Combine(sandbox.Dir, "notes.txt"), "mine");

        var run = await Install(sandbox, null, null, "--uninstall");

        await Assert.That(run.ExitCode).IsEqualTo(0);
        await Assert.That(sandbox.Files()).IsEquivalentTo(new[] { "notes.txt" });
        await Assert.That(run.Stdout).Contains("has other files in it, so the folder was left");
    }

    [Test]
    public async Task The_default_install_links_into_home_and_uninstall_removes_only_that_link()
    {
        using var sandbox = new Sandbox();
        using var release = Serve(NEW_VERSION);
        var dir = Path.Combine(sandbox.Home, ".local", "share", "starter");
        var link = Path.Combine(sandbox.Home, ".local", "bin", FakeRelease.ExeName);

        var run = await Run(sandbox, release, null, null);

        await Assert.That(run.ExitCode).IsEqualTo(0);
        await Assert.That(File.ResolveLinkTarget(link, returnFinalTarget: false)?.FullName).IsEqualTo(Path.Combine(dir, FakeRelease.ExeName));
        await Assert.That(run.Stdout).Contains($"export PATH=\"{Path.GetDirectoryName(link)}:$PATH\"");

        var again = await Run(sandbox, release, null, null);
        await Assert.That(again.Stdout).Contains("already installed");
        await Assert.That(again.Stdout).Contains("already linked");

        var gone = await Run(sandbox, null, null, null, "--uninstall");
        await Assert.That(gone.ExitCode).IsEqualTo(0);
        await Assert.That(File.Exists(link) || Directory.Exists(link) || new FileInfo(link).LinkTarget is not null).IsFalse();
        await Assert.That(Directory.Exists(dir)).IsFalse();
    }

    [Test]
    public async Task A_file_that_is_not_our_link_is_left_alone_without_force()
    {
        using var sandbox = new Sandbox();
        using var release = Serve(NEW_VERSION);
        var link = Path.Combine(sandbox.Home, ".local", "bin", FakeRelease.ExeName);
        Directory.CreateDirectory(Path.GetDirectoryName(link)!);
        File.WriteAllText(link, "mine");

        var run = await Run(sandbox, release, null, null);

        await Assert.That(run.ExitCode).IsEqualTo(0);
        await Assert.That(File.ReadAllText(link)).IsEqualTo("mine");
        await Assert.That(run.Stdout).Contains("left alone");
    }

    [Test]
    public async Task A_garbage_version_is_a_usage_error_with_exit_two()
    {
        using var sandbox = new Sandbox();
        using var release = Serve(NEW_VERSION);

        var run = await Install(sandbox, release, null, "--version", "not-a-version");

        await Assert.That(run.ExitCode).IsEqualTo(2);
        await Assert.That(run.Stderr).Contains("'not-a-version' is not a version");
        await Assert.That(run.Stderr).Contains("try: install.sh --version 1.2.3");
        await Assert.That(Directory.Exists(sandbox.Dir)).IsFalse();
        await Assert.That(release.Requests).IsEmpty();
    }

    [Test]
    public async Task An_unknown_argument_is_a_usage_error_with_exit_two()
    {
        using var sandbox = new Sandbox();

        var run = await Run(sandbox, null, null, null, "--bogus");

        await Assert.That(run.ExitCode).IsEqualTo(2);
        await Assert.That(run.Stderr).Contains("unknown argument '--bogus'");
    }

    [Test]
    public async Task A_missing_option_value_is_a_usage_error_with_exit_two()
    {
        using var sandbox = new Sandbox();

        var run = await Run(sandbox, null, null, null, "--install-dir");

        await Assert.That(run.ExitCode).IsEqualTo(2);
        await Assert.That(run.Stderr).Contains("needs a value");
    }

    [Test]
    public async Task Help_prints_usage_and_exits_zero()
    {
        using var sandbox = new Sandbox();

        var run = await Run(sandbox, null, null, null, "--help");

        await Assert.That(run.ExitCode).IsEqualTo(0);
        await Assert.That(run.Stdout).Contains("usage: install.sh");
    }

    [Test]
    public async Task An_option_wins_over_its_env_var()
    {
        using var sandbox = new Sandbox();
        using var release = Serve(NEW_VERSION);

        var run = await Install(sandbox, release, new Dictionary<string, string> { ["STARTER_VERSION"] = "garbage" }, "--version", NEW_VERSION);

        await Assert.That(run.ExitCode).IsEqualTo(0);
    }

    [Test]
    public async Task The_env_vars_work_alone_through_a_pipe()
    {
        using var sandbox = new Sandbox();
        using var release = Serve(NEW_VERSION);
        var environment = new Dictionary<string, string>
        {
            ["STARTER_INSTALL_DIR"] = sandbox.Dir,
            ["STARTER_NO_PATH"] = "1",
            ["STARTER_VERSION"] = NEW_VERSION,
        };

        var run = await Run(sandbox, release, environment, await File.ReadAllTextAsync(ScriptPath));

        await Assert.That(run.ExitCode).IsEqualTo(0);
        await Assert.That(await ExeVersion(sandbox.Exe)).IsEqualTo(NEW_VERSION);
    }

    [Test]
    public async Task Options_work_through_sh_dash_s()
    {
        using var sandbox = new Sandbox();
        using var release = Serve(NEW_VERSION);

        var run = await Run(sandbox, release, null, await File.ReadAllTextAsync(ScriptPath), "--install-dir", sandbox.Dir, "--no-path", "--version", NEW_VERSION);

        await Assert.That(run.ExitCode).IsEqualTo(0);
        await Assert.That(run.Lines.Any(l => l.StartsWith("done: installed starter 99.0.0", StringComparison.Ordinal))).IsTrue();
    }

    [Test]
    public async Task A_releases_url_that_is_not_plain_http_to_loopback_is_refused()
    {
        using var sandbox = new Sandbox();
        foreach (var url in new[] { "http://example.com/releases/latest", "https://127.0.0.1/releases/latest", "http://127.0.0.1.evil.example/releases/latest", "http://127.0.0.1:80@evil.example/x", "http://[::1]:1@evil/", "http://localhost@evil.example/x" })
        {
            var run = await Install(sandbox, null, new Dictionary<string, string> { [RELEASES_URL] = url });

            await Assert.That(run.ExitCode).IsEqualTo(2);
            await Assert.That(run.Stderr).Contains("STARTER_RELEASES_URL must be plain http to a loopback address");
            await Assert.That(Directory.Exists(sandbox.Dir)).IsFalse();
        }
    }
}
