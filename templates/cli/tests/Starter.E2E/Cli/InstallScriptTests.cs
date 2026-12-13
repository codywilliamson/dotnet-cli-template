using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using Starter.E2E.Harness;
using Starter.Tests.Update;

namespace Starter.E2E.Cli;

// install.ps1 against a loopback release server, in pwsh 7 and in windows powershell 5.1 when it exists.
// every run passes -NoPath: these tests never touch the real user PATH. the PATH helpers are checked on a fake registry key
public class InstallScriptTests
{
    const byte ESCAPE = 0x1b;
    const string RELEASES_URL = "STARTER_RELEASES_URL";
    // the module path pwsh 7 exports to its children, asked once
    static readonly Lazy<string> PwshModulePath = new(() =>
    {
        var psi = new ProcessStartInfo(RequireShell("pwsh"), ["-NoProfile", "-NonInteractive", "-Command", "$env:PSModulePath"]) { RedirectStandardOutput = true };
        using var process = Process.Start(psi)!;
        var value = process.StandardOutput.ReadToEnd().Trim();
        process.WaitForExit();
        return value;
    });
    const string WIN_RID = "win-x64";
    const string NEW_VERSION = "99.0.0";
    const string MARKER = "-new-build-marker";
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
        public Sandbox() => Root = Path.Combine(Path.GetTempPath(), "starter-e2e-installps1-" + Guid.NewGuid().ToString("N"));

        public string Root { get; }

        public string Dir => Path.Combine(Root, "bin");

        public string Exe => Path.Combine(Dir, FakeRelease.ExeName);

        // an install of the published exe, as if an earlier run had put it there
        public void SeedInstall()
        {
            Directory.CreateDirectory(Dir);
            File.Copy(NativeExe.Path, Exe);
        }

        public string[] Files() => Directory.Exists(Dir) ? Directory.GetFiles(Dir).Select(file => Path.GetFileName(file)).Order().ToArray() : [];

        public void Dispose()
        {
            // a just-run exe can stay locked for a moment (exiting process, scanner), so retry and then give up quietly
            for (var attempt = 0; attempt < 5 && Directory.Exists(Root); attempt++)
            {
                try
                {
                    Directory.Delete(Root, recursive: true);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    Thread.Sleep(200);
                }
            }
        }
    }

    // single quotes doubled, so a repo path with an apostrophe survives inside a '...' literal
    static string Q(string path) => path.Replace("'", "''");

    static string ScriptPath => Path.Combine(NativeExe.RepoRoot(), "install.ps1");

    static string? FindShell(string shell)
    {
        if (shell == "powershell")
        {
            var system = Environment.GetFolderPath(Environment.SpecialFolder.System);
            var path = Path.Combine(system, "WindowsPowerShell", "v1.0", "powershell.exe");
            return File.Exists(path) ? path : null;
        }

        var dirs = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);
        return dirs.Select(dir => Path.Combine(dir, shell + ".exe")).FirstOrDefault(File.Exists);
    }

    static string RequireShell(string shell)
    {
        if (!OperatingSystem.IsWindows())
        {
            Skip.Test("install.ps1 is Windows only");
        }

        var path = FindShell(shell);
        if (path is null)
        {
            Skip.Test($"{shell} is not installed");
        }

        return path!;
    }

    // the published exe with a marker appended, packed the way publish.yml packs a release: one folder, win-x64
    static byte[] ReleaseZip(string version, string marker = "") =>
        ReleaseZip(version, File.ReadAllBytes(NativeExe.Path).Concat(Encoding.ASCII.GetBytes(marker)).ToArray());

    static byte[] ReleaseZip(string version, byte[] exe)
    {
        using var memory = new MemoryStream();
        using (var zip = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
        {
            var entry = zip.CreateEntry($"starter-{version}-{WIN_RID}/{FakeRelease.ExeName}");
            using var stream = entry.Open();
            stream.Write(exe);
        }

        return memory.ToArray();
    }

    static FakeRelease Serve(string version, bool badChecksum = false, string marker = MARKER) =>
        FakeRelease.Start("v" + version, badChecksum, WIN_RID, ReleaseZip(version, marker));

    static async Task<ScriptRun> RunScript(string shell, FakeRelease? release, IReadOnlyDictionary<string, string>? environment, params string[] args)
    {
        var psi = new ProcessStartInfo(RequireShell(shell), ["-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", ScriptPath, .. args])
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        return await Start(psi, release, environment);
    }

    static async Task<ScriptRun> RunCommand(string shell, FakeRelease? release, IReadOnlyDictionary<string, string>? environment, string command)
    {
        var psi = new ProcessStartInfo(RequireShell(shell), ["-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command", command])
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        return await Start(psi, release, environment);
    }

    static async Task<ScriptRun> Start(ProcessStartInfo psi, FakeRelease? release, IReadOnlyDictionary<string, string>? environment)
    {
        foreach (var name in ScrubbedVariables)
        {
            psi.Environment.Remove(name);
        }

        // a 5.1 started from pwsh 7 (a terminal, a CI runner) inherits pwsh's module path, which breaks
        // 5.1's script-module commands such as Get-FileHash. run 5.1 that way so the script can't depend on them
        if (psi.FileName.EndsWith("powershell.exe", StringComparison.OrdinalIgnoreCase))
        {
            psi.Environment["PSModulePath"] = PwshModulePath.Value;
        }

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
        using var cts = new CancellationTokenSource(RunTimeout);
        await process.WaitForExitAsync(cts.Token);
        await Task.WhenAll(copyOut, copyErr);
        return new ScriptRun(process.ExitCode, stdout.ToArray(), stderr.ToArray());
    }

    static async Task<string> ExeVersion(string exe)
    {
        var psi = new ProcessStartInfo(exe, "--version") { RedirectStandardOutput = true, RedirectStandardError = true };
        using var process = Process.Start(psi)!;
        var text = await process.StandardOutput.ReadToEndAsync();
        await process.WaitForExitAsync();
        return text.Trim().Split(' ')[0];
    }

    [Test]
    [Arguments("pwsh")]
    [Arguments("powershell")]
    public async Task Fresh_install_puts_a_working_exe_in_the_dir_and_exits_zero(string shell)
    {
        using var sandbox = new Sandbox();
        using var release = Serve(NEW_VERSION);

        var run = await RunScript(shell, release, null, "-InstallDir", sandbox.Dir, "-NoPath");

        await Assert.That(run.ExitCode).IsEqualTo(0);
        await Assert.That(sandbox.Files()).IsEquivalentTo(new[] { FakeRelease.ExeName });
        await Assert.That(await ExeVersion(sandbox.Exe)).Matches(@"^\d+\.\d+\.\d+$");
        await Assert.That(run.Lines.Any(l => l.StartsWith("ok resolve", StringComparison.Ordinal))).IsTrue();
        await Assert.That(run.Lines.Any(l => l.StartsWith("ok download", StringComparison.Ordinal) && l.Contains($"starter-{NEW_VERSION}-{WIN_RID}.zip"))).IsTrue();
        await Assert.That(run.Lines.Any(l => l.StartsWith("ok verify", StringComparison.Ordinal) && l.Contains("sha256 ok"))).IsTrue();
        await Assert.That(run.Lines.Any(l => l.StartsWith("ok install", StringComparison.Ordinal))).IsTrue();
        await Assert.That(run.Lines.Any(l => l.StartsWith("- path (skipped:", StringComparison.Ordinal))).IsTrue();
        await Assert.That(run.Lines.Any(l => l.StartsWith("ok check", StringComparison.Ordinal))).IsTrue();
        await Assert.That(run.Lines.Any(l => l.StartsWith("done: installed starter 99.0.0", StringComparison.Ordinal))).IsTrue();
        // -NoPath means starter is not on PATH, so the hint carries the full path
        await Assert.That(run.Lines).Contains($"try: & '{sandbox.Exe}' --help");
    }

    [Test]
    [Arguments("pwsh")]
    [Arguments("powershell")]
    public async Task Rerunning_the_same_version_changes_nothing_and_exits_zero(string shell)
    {
        using var sandbox = new Sandbox();
        sandbox.SeedInstall();
        var current = await ExeVersion(sandbox.Exe);
        using var release = Serve(current, marker: "");
        var before = File.GetLastWriteTimeUtc(sandbox.Exe);
        var length = new FileInfo(sandbox.Exe).Length;
        File.WriteAllText(sandbox.Exe + ".old", "stale leftover");

        var run = await RunScript(shell, release, null, "-InstallDir", sandbox.Dir, "-NoPath");

        await Assert.That(run.ExitCode).IsEqualTo(0);
        await Assert.That(run.Stdout).Contains($"already installed, starter {current}");
        await Assert.That(run.Lines.Any(l => l.StartsWith("- download (skipped: already installed)", StringComparison.Ordinal))).IsTrue();
        await Assert.That(File.GetLastWriteTimeUtc(sandbox.Exe)).IsEqualTo(before);
        await Assert.That(new FileInfo(sandbox.Exe).Length).IsEqualTo(length);
        await Assert.That(release.Requests.Any(r => r.Contains("/download/", StringComparison.Ordinal))).IsFalse();
        // the sweep still runs on a no-op
        await Assert.That(sandbox.Files()).IsEquivalentTo(new[] { FakeRelease.ExeName });
    }

    [Test]
    [Arguments("pwsh")]
    [Arguments("powershell")]
    public async Task A_different_version_is_installed_over_the_old_one(string shell)
    {
        using var sandbox = new Sandbox();
        sandbox.SeedInstall();
        var current = await ExeVersion(sandbox.Exe);
        var oldLength = new FileInfo(sandbox.Exe).Length;
        using var release = Serve(NEW_VERSION);

        var run = await RunScript(shell, release, null, "-InstallDir", sandbox.Dir, "-NoPath");

        await Assert.That(run.ExitCode).IsEqualTo(0);
        await Assert.That(new FileInfo(sandbox.Exe).Length).IsEqualTo(oldLength + MARKER.Length);
        await Assert.That(run.Stdout).Contains($"{current} -> {NEW_VERSION}");
        await Assert.That(run.Lines.Any(l => l.StartsWith($"done: updated starter {current} to {NEW_VERSION}", StringComparison.Ordinal))).IsTrue();
        await Assert.That(sandbox.Files()).IsEquivalentTo(new[] { FakeRelease.ExeName });
    }

    [Test]
    [Arguments("pwsh")]
    [Arguments("powershell")]
    public async Task Force_reinstalls_the_same_version(string shell)
    {
        using var sandbox = new Sandbox();
        sandbox.SeedInstall();
        var current = await ExeVersion(sandbox.Exe);
        var oldLength = new FileInfo(sandbox.Exe).Length;
        using var release = Serve(current);

        var run = await RunScript(shell, release, null, "-InstallDir", sandbox.Dir, "-NoPath", "-Force");

        await Assert.That(run.ExitCode).IsEqualTo(0);
        await Assert.That(new FileInfo(sandbox.Exe).Length).IsEqualTo(oldLength + MARKER.Length);
        await Assert.That(run.Stdout).Contains($"reinstalled {current}");
    }

    [Test]
    [Arguments("pwsh")]
    [Arguments("powershell")]
    public async Task Leftover_old_copies_are_swept_by_exact_name_only(string shell)
    {
        using var sandbox = new Sandbox();
        sandbox.SeedInstall();
        var current = await ExeVersion(sandbox.Exe);
        using var release = Serve(current);
        foreach (var name in new[] { "starter.exe.old", "starter.exe.old.2", "starter.exe.oldish", "other.exe.old" })
        {
            File.WriteAllText(Path.Combine(sandbox.Dir, name), "x");
        }

        var run = await RunScript(shell, release, null, "-InstallDir", sandbox.Dir, "-NoPath");

        await Assert.That(run.ExitCode).IsEqualTo(0);
        await Assert.That(sandbox.Files()).IsEquivalentTo(new[] { FakeRelease.ExeName, "other.exe.old", "starter.exe.oldish" }.Order());
    }

    [Test]
    [Arguments("pwsh")]
    [Arguments("powershell")]
    public async Task A_broken_installed_exe_is_replaced(string shell)
    {
        using var sandbox = new Sandbox();
        Directory.CreateDirectory(sandbox.Dir);
        File.WriteAllText(sandbox.Exe, "not an executable");
        using var release = Serve(NEW_VERSION);

        var run = await RunScript(shell, release, null, "-InstallDir", sandbox.Dir, "-NoPath");

        await Assert.That(run.ExitCode).IsEqualTo(0);
        await Assert.That(await ExeVersion(sandbox.Exe)).Matches(@"^\d+\.\d+\.\d+$");
        await Assert.That(sandbox.Files()).IsEquivalentTo(new[] { FakeRelease.ExeName });
    }

    [Test]
    [Arguments("pwsh")]
    [Arguments("powershell")]
    public async Task A_bad_checksum_exits_one_and_leaves_the_old_install_untouched(string shell)
    {
        using var sandbox = new Sandbox();
        sandbox.SeedInstall();
        var length = new FileInfo(sandbox.Exe).Length;
        using var release = Serve(NEW_VERSION, badChecksum: true);

        var run = await RunScript(shell, release, null, "-InstallDir", sandbox.Dir, "-NoPath");

        await Assert.That(run.ExitCode).IsEqualTo(1);
        await Assert.That(run.Stderr).Contains("sha256 mismatch");
        await Assert.That(run.Lines.Any(l => l.StartsWith("FAILED verify", StringComparison.Ordinal))).IsTrue();
        await Assert.That(new FileInfo(sandbox.Exe).Length).IsEqualTo(length);
        await Assert.That(sandbox.Files()).IsEquivalentTo(new[] { FakeRelease.ExeName });
    }

    [Test]
    [Arguments("pwsh")]
    [Arguments("powershell")]
    public async Task A_bad_checksum_on_a_fresh_dir_installs_nothing(string shell)
    {
        using var sandbox = new Sandbox();
        using var release = Serve(NEW_VERSION, badChecksum: true);

        var run = await RunScript(shell, release, null, "-InstallDir", sandbox.Dir, "-NoPath");

        await Assert.That(run.ExitCode).IsEqualTo(1);
        await Assert.That(Directory.Exists(sandbox.Dir)).IsFalse();
    }

    [Test]
    [Arguments("pwsh")]
    [Arguments("powershell")]
    public async Task Redirected_output_has_no_escape_bytes_on_success_or_failure(string shell)
    {
        using var sandbox = new Sandbox();
        using var good = Serve(NEW_VERSION);
        using var bad = Serve(NEW_VERSION, badChecksum: true);

        var ok = await RunScript(shell, good, null, "-InstallDir", sandbox.Dir, "-NoPath");
        var failed = await RunScript(shell, bad, null, "-InstallDir", sandbox.Dir, "-NoPath", "-Force");

        await Assert.That(ok.ExitCode).IsEqualTo(0);
        await Assert.That(failed.ExitCode).IsEqualTo(1);
        foreach (var bytes in new[] { ok.StdoutBytes, ok.StderrBytes, failed.StdoutBytes, failed.StderrBytes })
        {
            await Assert.That(bytes.Contains(ESCAPE)).IsFalse();
        }
    }

    [Test]
    [Arguments("pwsh")]
    [Arguments("powershell")]
    public async Task Agent_mode_ends_stderr_with_one_summary_line(string shell)
    {
        using var sandbox = new Sandbox();
        using var release = Serve(NEW_VERSION);

        var run = await RunScript(shell, release, new Dictionary<string, string> { ["CLAUDECODE"] = "1" }, "-InstallDir", sandbox.Dir, "-NoPath");

        await Assert.That(run.ExitCode).IsEqualTo(0);
        await Assert.That(run.ErrLines).HasSingleItem();
        await Assert.That(run.ErrLines[^1]).Matches($@"^install: starter {Regex.Escape(NEW_VERSION)} -> {Regex.Escape(sandbox.Dir)}, \d+(\.\d)?m?s$");
        await Assert.That(run.Lines.Any(l => l.StartsWith("ok install", StringComparison.Ordinal))).IsTrue();
    }

    [Test]
    [Arguments("pwsh")]
    [Arguments("powershell")]
    public async Task Uninstall_removes_the_install_and_a_second_uninstall_exits_zero(string shell)
    {
        using var sandbox = new Sandbox();
        using var release = Serve(NEW_VERSION);
        await RunScript(shell, release, null, "-InstallDir", sandbox.Dir, "-NoPath");
        File.WriteAllText(sandbox.Exe + ".old", "leftover");

        var first = await RunScript(shell, null, null, "-InstallDir", sandbox.Dir, "-NoPath", "-Uninstall");
        var second = await RunScript(shell, null, null, "-InstallDir", sandbox.Dir, "-NoPath", "-Uninstall");

        await Assert.That(first.ExitCode).IsEqualTo(0);
        await Assert.That(first.Lines.Any(l => l.StartsWith("done: uninstalled starter", StringComparison.Ordinal))).IsTrue();
        await Assert.That(Directory.Exists(sandbox.Dir)).IsFalse();
        await Assert.That(second.ExitCode).IsEqualTo(0);
        await Assert.That(second.Lines.Any(l => l.StartsWith("done: starter was not installed", StringComparison.Ordinal))).IsTrue();
    }

    [Test]
    [Arguments("pwsh")]
    [Arguments("powershell")]
    public async Task Uninstall_keeps_a_folder_that_holds_other_files(string shell)
    {
        using var sandbox = new Sandbox();
        sandbox.SeedInstall();
        File.WriteAllText(Path.Combine(sandbox.Dir, "notes.txt"), "mine");

        var run = await RunScript(shell, null, null, "-InstallDir", sandbox.Dir, "-NoPath", "-Uninstall");

        await Assert.That(run.ExitCode).IsEqualTo(0);
        await Assert.That(sandbox.Files()).IsEquivalentTo(new[] { "notes.txt" });
        // the folder stays, so it must stay on PATH too (the step reports why even with -NoPath)
        await Assert.That(run.Lines).Contains("- path (skipped: folder still has other files)");
    }

    [Test]
    [Arguments("pwsh")]
    [Arguments("powershell")]
    public async Task A_garbage_version_is_a_usage_error_with_exit_two(string shell)
    {
        using var sandbox = new Sandbox();
        using var release = Serve(NEW_VERSION);

        var run = await RunScript(shell, release, null, "-InstallDir", sandbox.Dir, "-NoPath", "-Version", "not-a-version");

        await Assert.That(run.ExitCode).IsEqualTo(2);
        await Assert.That(run.Stderr).Contains("'not-a-version' is not a version");
        await Assert.That(run.Stderr).Contains("try: install.ps1 -Version 1.2.3");
        await Assert.That(run.Stderr).DoesNotContain("At line:");
        await Assert.That(Directory.Exists(sandbox.Dir)).IsFalse();
        await Assert.That(release.Requests).IsEmpty();
    }

    [Test]
    [Arguments("pwsh")]
    [Arguments("powershell")]
    public async Task An_unknown_argument_is_a_usage_error_with_exit_two(string shell)
    {
        var run = await RunScript(shell, null, null, "-Bogus");

        await Assert.That(run.ExitCode).IsEqualTo(2);
        await Assert.That(run.Stderr).Contains("unknown argument");
    }

    [Test]
    [Arguments("pwsh")]
    [Arguments("powershell")]
    public async Task A_param_wins_over_its_env_var(string shell)
    {
        using var sandbox = new Sandbox();
        using var release = Serve(NEW_VERSION);

        var run = await RunScript(shell, release, new Dictionary<string, string> { ["STARTER_VERSION"] = "garbage" }, "-Version", NEW_VERSION, "-InstallDir", sandbox.Dir, "-NoPath");

        await Assert.That(run.ExitCode).IsEqualTo(0);
    }

    [Test]
    [Arguments("pwsh")]
    [Arguments("powershell")]
    public async Task The_env_vars_work_alone_through_iex(string shell)
    {
        using var sandbox = new Sandbox();
        using var release = Serve(NEW_VERSION);
        var environment = new Dictionary<string, string>
        {
            ["STARTER_INSTALL_DIR"] = sandbox.Dir,
            ["STARTER_NO_PATH"] = "1",
        };

        var run = await RunCommand(shell, release, environment, $"Get-Content -Raw -LiteralPath '{Q(ScriptPath)}' | Invoke-Expression; 'shell alive ' + $LASTEXITCODE");

        await Assert.That(run.ExitCode).IsEqualTo(0);
        await Assert.That(run.Lines).Contains("shell alive 0");
        await Assert.That(File.Exists(sandbox.Exe)).IsTrue();
    }

    [Test]
    [Arguments("pwsh")]
    [Arguments("powershell")]
    public async Task A_failure_under_iex_or_a_scriptblock_returns_instead_of_exiting_the_shell(string shell)
    {
        var viaIex = await RunCommand(shell, null, new Dictionary<string, string> { ["STARTER_VERSION"] = "garbage" },
            $"Get-Content -Raw -LiteralPath '{Q(ScriptPath)}' | Invoke-Expression; 'shell alive ' + $LASTEXITCODE");
        var viaBlock = await RunCommand(shell, null, null,
            $"& ([scriptblock]::Create((Get-Content -Raw -LiteralPath '{Q(ScriptPath)}'))) -Version garbage; 'shell alive ' + $LASTEXITCODE");

        foreach (var run in new[] { viaIex, viaBlock })
        {
            await Assert.That(run.ExitCode).IsEqualTo(0);
            await Assert.That(run.Lines).Contains("shell alive 2");
            await Assert.That(run.Stderr).Contains("is not a version");
            await Assert.That(run.Stderr).DoesNotContain("At line:");
        }
    }

    [Test]
    [Arguments("pwsh")]
    [Arguments("powershell")]
    public async Task The_path_helpers_keep_other_entries_and_the_value_kind_on_a_fake_key(string shell)
    {
        // pulls the two helpers out of install.ps1 with the parser and runs them on an object that stands in for the registry key
        var script = $$"""
            $ErrorActionPreference = 'Stop'
            $names = 'Get-PathKind', 'Test-PathEntry', 'Add-ToPathValue', 'Clear-FromPathValue'
            $ast = [Management.Automation.Language.Parser]::ParseFile('{{Q(ScriptPath)}}', [ref]$null, [ref]$null)
            $found = $ast.FindAll({ param($n) $n -is [Management.Automation.Language.FunctionDefinitionAst] -and $names -contains $n.Name }, $true)
            foreach ($f in $found) { Invoke-Expression $f.Extent.Text }
            function New-FakeKey($raw, $kind) {
                $k = New-Object psobject -Property @{ Raw = $raw; Kind = $kind; Writes = 0 }
                $k | Add-Member ScriptMethod GetValue { param($n, $d, $o) $this.Raw }
                $k | Add-Member ScriptMethod GetValueKind { param($n) $this.Kind }
                $k | Add-Member ScriptMethod SetValue { param($n, $v, $kind) $this.Raw = $v; $this.Kind = $kind; $this.Writes++ }
                $k
            }
            $expand = [Microsoft.Win32.RegistryValueKind]::ExpandString
            $plain = [Microsoft.Win32.RegistryValueKind]::String
            $dir = 'C:\Apps\tool'

            $k = New-FakeKey '%USERPROFILE%\bin;C:\Tools;' $expand
            'add ' + (Add-ToPathValue $k $dir) + ' ' + $k.Raw + ' ' + $k.Kind
            'add again ' + (Add-ToPathValue $k $dir) + ' writes=' + $k.Writes
            'remove ' + (Clear-FromPathValue $k $dir) + ' ' + $k.Raw + ' ' + $k.Kind
            'remove again ' + (Clear-FromPathValue $k $dir) + ' writes=' + $k.Writes

            $k = New-FakeKey 'C:\Apps\tool\;C:\Tools' $plain
            'present with slash ' + (Add-ToPathValue $k $dir) + ' writes=' + $k.Writes
            'remove slash form ' + (Clear-FromPathValue $k $dir) + ' ' + $k.Raw + ' ' + $k.Kind

            $env:TOOLDIR = $dir
            $k = New-FakeKey '%TOOLDIR%;C:\Tools' $expand
            'present as variable ' + (Add-ToPathValue $k $dir) + ' writes=' + $k.Writes
            'remove variable form ' + (Clear-FromPathValue $k $dir) + ' ' + $k.Raw

            $k = New-FakeKey '' $expand
            'empty ' + (Add-ToPathValue $k $dir) + ' ' + $k.Raw
            """;
        using var sandbox = new Sandbox();
        Directory.CreateDirectory(sandbox.Root);
        var file = Path.Combine(sandbox.Root, "path-helpers.ps1");
        File.WriteAllText(file, script);

        var run = await RunFile(shell, file);

        await Assert.That(run.ExitCode).IsEqualTo(0);
        await Assert.That(run.Lines).IsEquivalentTo(new[]
        {
            @"add added %USERPROFILE%\bin;C:\Tools;C:\Apps\tool ExpandString",
            "add again present writes=1",
            @"remove removed %USERPROFILE%\bin;C:\Tools ExpandString",
            "remove again absent writes=2",
            "present with slash present writes=0",
            @"remove slash form removed C:\Tools String",
            "present as variable present writes=0",
            @"remove variable form removed C:\Tools",
            @"empty added C:\Apps\tool",
        });
    }

    [Test]
    [Arguments("pwsh")]
    [Arguments("powershell")]
    public async Task A_failing_new_exe_restores_the_old_one_and_fails(string shell)
    {
        using var sandbox = new Sandbox();
        sandbox.SeedInstall();
        var length = new FileInfo(sandbox.Exe).Length;
        using var release = FakeRelease.Start("v" + NEW_VERSION, false, WIN_RID, ReleaseZip(NEW_VERSION, Encoding.ASCII.GetBytes("not an executable")));

        var run = await RunScript(shell, release, null, "-InstallDir", sandbox.Dir, "-NoPath");

        await Assert.That(run.ExitCode).IsEqualTo(1);
        await Assert.That(run.Stderr).Contains("the new exe did not run, the old one was restored");
        await Assert.That(new FileInfo(sandbox.Exe).Length).IsEqualTo(length);
        await Assert.That(await ExeVersion(sandbox.Exe)).Matches(@"^\d+\.\d+\.\d+$");
        await Assert.That(sandbox.Files()).IsEquivalentTo(new[] { FakeRelease.ExeName });
    }

    [Test]
    [Arguments("pwsh")]
    [Arguments("powershell")]
    public async Task A_failing_new_exe_on_a_fresh_dir_leaves_nothing_behind(string shell)
    {
        using var sandbox = new Sandbox();
        using var release = FakeRelease.Start("v" + NEW_VERSION, false, WIN_RID, ReleaseZip(NEW_VERSION, Encoding.ASCII.GetBytes("not an executable")));

        var run = await RunScript(shell, release, null, "-InstallDir", sandbox.Dir, "-NoPath");

        await Assert.That(run.ExitCode).IsEqualTo(1);
        await Assert.That(sandbox.Files()).IsEmpty();
        await Assert.That(Directory.Exists(sandbox.Dir)).IsFalse();
    }

    [Test]
    [Arguments("pwsh")]
    [Arguments("powershell")]
    public async Task Iex_leaves_the_callers_variables_alone(string shell)
    {
        using var sandbox = new Sandbox();
        using var release = Serve(NEW_VERSION);
        var environment = new Dictionary<string, string> { ["STARTER_INSTALL_DIR"] = sandbox.Dir, ["STARTER_NO_PATH"] = "1" };

        var run = await RunCommand(shell, release, environment,
            $"$Force = 'mine'; $Version = 'mine2'; $InstallDir = 'mine3'; Get-Content -Raw -LiteralPath '{Q(ScriptPath)}' | Invoke-Expression; \"kept $Force $Version $InstallDir\"");

        await Assert.That(run.ExitCode).IsEqualTo(0);
        await Assert.That(run.Lines).Contains("kept mine mine2 mine3");
        await Assert.That(File.Exists(sandbox.Exe)).IsTrue();
    }

    [Test]
    [Arguments("pwsh")]
    [Arguments("powershell")]
    public async Task A_caller_script_survives_the_scriptblock_and_iex_forms_failing(string shell)
    {
        using var sandbox = new Sandbox();
        Directory.CreateDirectory(sandbox.Root);
        var caller = Path.Combine(sandbox.Root, "caller.ps1");
        File.WriteAllText(caller, $$"""
            & ([scriptblock]::Create((Get-Content -Raw -LiteralPath '{{Q(ScriptPath)}}'))) -Version garbage
            'alive after scriptblock'
            $env:STARTER_VERSION = 'garbage'
            Get-Content -Raw -LiteralPath '{{Q(ScriptPath)}}' | Invoke-Expression
            'alive after iex'
            """);

        var run = await RunFile(shell, caller);

        await Assert.That(run.ExitCode).IsEqualTo(0);
        await Assert.That(run.Lines).Contains("alive after scriptblock");
        await Assert.That(run.Lines).Contains("alive after iex");
    }

    [Test]
    [Arguments("pwsh")]
    [Arguments("powershell")]
    public async Task A_drive_root_install_dir_keeps_its_backslash(string shell)
    {
        var root = Path.GetPathRoot(Path.GetTempPath())!;

        var run = await RunScript(shell, null, null, "-InstallDir", root, "-NoPath", "-Uninstall");

        await Assert.That(run.ExitCode).IsEqualTo(0);
        await Assert.That(run.Lines).Contains($"target       {root}");
    }

    [Test]
    [Arguments("pwsh")]
    [Arguments("powershell")]
    public async Task The_version_helpers_compare_numerically_and_ignore_build_metadata(string shell)
    {
        var script = $$"""
            $ErrorActionPreference = 'Stop'
            $names = 'Get-VersionCore', 'Compare-Version', 'Test-SameVersion'
            $ast = [Management.Automation.Language.Parser]::ParseFile('{{Q(ScriptPath)}}', [ref]$null, [ref]$null)
            $found = $ast.FindAll({ param($n) $n -is [Management.Automation.Language.FunctionDefinitionAst] -and $names -contains $n.Name }, $true)
            foreach ($f in $found) { Invoke-Expression $f.Extent.Text }
            'older ' + (Compare-Version '1.6.1' '1.7.0')
            'newer ' + (Compare-Version '1.7.0' '1.6.1')
            'numeric ' + (Compare-Version '1.10.0' '1.9.0')
            'prerelease core ' + (Compare-Version '1.2.3-rc.1' '1.2.3')
            'build ' + (Compare-Version '1.2.3+b5' '1.2.3')
            'same with build ' + (Test-SameVersion '1.2.3+b5' '1.2.3+b6')
            'same prerelease differs ' + (Test-SameVersion '1.2.3-rc.1' '1.2.3')
            """;
        using var sandbox = new Sandbox();
        Directory.CreateDirectory(sandbox.Root);
        var file = Path.Combine(sandbox.Root, "version-helpers.ps1");
        File.WriteAllText(file, script);

        var run = await RunFile(shell, file);

        await Assert.That(run.ExitCode).IsEqualTo(0);
        await Assert.That(run.Lines).IsEquivalentTo(new[]
        {
            "older -1", "newer 1", "numeric 1", "prerelease core 0", "build 0", "same with build True", "same prerelease differs False",
        });
    }

    [Test]
    [Arguments("pwsh")]
    [Arguments("powershell")]
    public async Task The_environment_broadcast_helper_runs_and_reports_success(string shell)
    {
        // WM_SETTINGCHANGE with "Environment" and no change behind it is harmless to every window that gets it
        var script = $$"""
            $ErrorActionPreference = 'Stop'
            $ast = [Management.Automation.Language.Parser]::ParseFile('{{Q(ScriptPath)}}', [ref]$null, [ref]$null)
            $found = $ast.FindAll({ param($n) $n -is [Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -eq 'Send-EnvironmentChange' }, $true)
            foreach ($f in $found) { Invoke-Expression $f.Extent.Text }
            'broadcast ' + (Send-EnvironmentChange)
            """;
        using var sandbox = new Sandbox();
        Directory.CreateDirectory(sandbox.Root);
        var file = Path.Combine(sandbox.Root, "broadcast.ps1");
        File.WriteAllText(file, script);

        var run = await RunFile(shell, file);

        await Assert.That(run.ExitCode).IsEqualTo(0);
        await Assert.That(run.Lines).Contains("broadcast True");
    }

    static async Task<ScriptRun> RunFile(string shell, string file)
    {
        var psi = new ProcessStartInfo(RequireShell(shell), ["-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", file])
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        return await Start(psi, null, null);
    }
}
