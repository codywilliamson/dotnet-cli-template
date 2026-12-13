#:package XenoAtom.Terminal@2.2.0
#:property RestorePackagesWithLockFile=false

using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using XenoAtom.Terminal;

Console.OutputEncoding = new UTF8Encoding(false);
return Build.Run(args);

static class Build
{
    const int EXIT_USAGE = 2;
    const string TEMPLATE_PACKAGE = "Spectacl3.Templates";

    static readonly string Root = AppContext.GetData("EntryPointFileDirectoryPath") as string ?? Directory.GetCurrentDirectory();
    static readonly string Artifacts = Path.Combine(Root, "artifacts");
    static readonly string Nupkgs = Path.Combine(Artifacts, "nupkg");
    static readonly string Work = Path.Combine(Artifacts, "template-tests");
    static readonly string Hive = Path.Combine(Work, "hive");

    sealed record Combo(string Label, string Name, string[] Flags);

    static readonly Combo[] Combos =
    [
        new("defaults", "Acme.Tools", []),
        new("minimal", "Widget", ["--e2e", "false", "--mcp", "false", "--release", "false"]),
        new("full", "Widget", ["--mcp", "true"]),
        new("bare", "Widget", ["--oss", "false", "--e2e", "false", "--release", "false"]),
    ];

    // the combo whose scaffolded build.cs is also checked in agent mode and under github actions
    const string BUILD_SCRIPT_COMBO = "defaults";

    public static int Run(string[] args)
    {
        if (args is ["-h"] or ["--help"])
        {
            Console.Out.WriteLine(Report.UsageText());
            return 0;
        }

        var options = Options.Parse(args);
        Step[]? steps = options?.Target switch
        {
            "pack" => [PackStep()],
            "test" or "ci" => [PackStep(), .. TestSteps()],
            _ => null,
        };
        if (options is null || steps is null)
        {
            Console.Error.WriteLine(Report.UsageText());
            return EXIT_USAGE;
        }

        var mode = Mode.Detect(options);
        Report.Banner(options, steps.Length, mode);
        var results = RunAll(steps, mode);
        Report.Summary(options, results, mode);
        GitHub.WriteStepSummary(options, results);
        return results.FirstOrDefault(r => r.Outcome == Outcome.Failed)?.ExitCode ?? 0;
    }

    // emptied first: a leftover older nupkg would otherwise be the one the install step picks up
    static Step PackStep() => new("pack", io =>
    {
        if (Directory.Exists(Nupkgs))
        {
            Directory.Delete(Nupkgs, recursive: true);
        }
        return io.Dotnet(Root, "pack", "Spectacl3.Templates.csproj", "-c", "Release", "-o", Nupkgs);
    });

    static Step[] TestSteps()
    {
        List<Step> steps =
        [
            new("clean", io =>
            {
                if (Directory.Exists(Work))
                {
                    Directory.Delete(Work, recursive: true);
                }
                Directory.CreateDirectory(Work);
                return 0;
            }),
            new("install", io => io.Dotnet(Root, ["new", "install", Directory.GetFiles(Nupkgs, "Spectacl3.Templates.*.nupkg").Single(), "--force", .. HiveFlag()])),
        ];

        foreach (var combo in Combos)
        {
            var dir = Path.Combine(Work, combo.Label);
            steps.Add(new($"s3-cli {combo.Label} ({combo.Name})", io =>
                io.Dotnet(Work, ["new", "s3-cli", "-n", combo.Name, "-o", dir, .. combo.Flags, .. HiveFlag()])));
            steps.Add(new($"ci in {combo.Label}", io => io.Dotnet(dir, "build.cs", "ci")));
            if (combo.Label == BUILD_SCRIPT_COMBO)
            {
                steps.Add(new($"build.cs agent mode ({combo.Label})", io => CheckBuildScript(io, dir)));
                steps.Add(new($"github-setup dry run ({combo.Label})", io => io.Dotnet(dir, "run", "eng/github-setup.cs", "--", "--dry-run")));
            }
        }

        var script = Path.Combine(Work, "script");
        steps.Add(new("s3-script new", io => io.Dotnet(Work, ["new", "s3-script", "-n", "sample", "-o", script, .. HiveFlag()])));
        steps.Add(new("s3-script run", io => io.Dotnet(script, "run", "sample.cs", "--", ".")));
        steps.Add(new("s3-script agent output", io => CheckScript(io, script, agentEnv: true, "sample.cs", "--", ".")));
        steps.Add(new("s3-script --json output", io => CheckScript(io, script, agentEnv: false, "sample.cs", "--", ".", "--json")));
        steps.Add(new("s3-script usage exits 2", io => CheckScriptUsage(io, script)));
        steps.Add(new("s3-script publish", io => io.Dotnet(script, "publish", "sample.cs")));
        steps.Add(new("uninstall", io => io.Dotnet(Root, ["new", "uninstall", TEMPLATE_PACKAGE, .. HiveFlag()])));
        return [.. steps];
    }

    // run the script like an agent would and check what it printed
    static int CheckScript(StepIo io, string script, bool agentEnv, params string[] args)
    {
        var (exit, stdout, stderr) = Capture(script, agentEnv ? new() { ["CLAUDECODE"] = "1" } : new(), ["run", .. args]);
        var json = args.Contains("--json");
        var problems = new List<string>();
        if (exit != 0)
        {
            problems.Add($"exit {exit}");
        }
        if (stdout.Contains((char)0x1b))
        {
            problems.Add("stdout has an ESC byte");
        }
        if (agentEnv && !stderr.Contains("sample: ", StringComparison.Ordinal))
        {
            problems.Add("no agent footer on stderr");
        }
        if (json)
        {
            foreach (var line in stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                try
                {
                    using var doc = JsonDocument.Parse(line);
                    _ = doc.RootElement.GetProperty("step");
                }
                catch (Exception e) when (e is JsonException or KeyNotFoundException)
                {
                    problems.Add($"bad json line: {line}");
                }
            }
        }

        io.Line(stdout.TrimEnd());
        io.Line($"stderr: {stderr.Trim()}");
        problems.ForEach(p => io.Line($"problem: {p}"));
        return problems.Count;
    }

    static int CheckScriptUsage(StepIo io, string script)
    {
        var (exit, _, stderr) = Capture(script, new(), ["run", "sample.cs"]);
        io.Line($"exit {exit}: {stderr.Trim()}");
        return exit == 2 && stderr.Contains("usage:") && stderr.Contains("example:") ? 0 : 1;
    }

    // the scaffolded build.cs has three behaviors that only show in a real run: a passing agent run,
    // a failing one with the tail and log path, and the github annotations plus step summary
    static int CheckBuildScript(StepIo io, string dir)
    {
        var problems = new List<string>();
        var summary = Path.Combine(Work, "step-summary.md");
        File.Delete(summary);

        var (okExit, okOut, _) = Capture(dir, new() { ["CLAUDECODE"] = "1" }, ["build.cs", "restore", "--agent"]);
        io.Line(okOut.TrimEnd());
        Expect(problems, okExit == 0, $"agent restore exited {okExit}");
        Expect(problems, Regex.IsMatch(okOut, @"^ok restore \d+(\.\d)?s\r?$", RegexOptions.Multiline), "no `ok restore` line");
        Expect(problems, okOut.Contains("done: restore passed in"), "no done line");
        Expect(problems, !okOut.Contains((char)0x1b), "agent output has an ESC byte");
        Expect(problems, !okOut.Contains("$ dotnet"), "agent output streamed the child command");
        Expect(problems, File.Exists(Path.Combine(dir, "artifacts", "logs", "restore.log")), "no artifacts/logs/restore.log");

        // an unknown runtime identifier is a cheap way to make publish fail
        var (badExit, badOut, _) = Capture(dir, new() { ["CLAUDECODE"] = "1" }, ["build.cs", "publish", "--rid", "bogus-rid", "--agent"]);
        io.Line(badOut.TrimEnd());
        Expect(problems, badExit != 0 && badExit != 2, $"failing publish exited {badExit}");
        Expect(problems, Regex.IsMatch(badOut, @"^FAILED publish \d+(\.\d)?s \(exit \d+\)\r?$", RegexOptions.Multiline), "no FAILED line");
        Expect(problems, badOut.Contains("NETSDK1083"), "the failing step's output was not printed");
        Expect(problems, badOut.Contains("full log in artifacts/logs/publish.log"), "no log path");
        Expect(problems, !badOut.Contains((char)0x1b), "failure output has an ESC byte");

        var (ghExit, ghOut, _) = Capture(dir, new() { ["GITHUB_ACTIONS"] = "true", ["GITHUB_STEP_SUMMARY"] = summary }, ["build.cs", "publish", "--rid", "bogus-rid"]);
        io.Line(ghOut.TrimEnd());
        Expect(problems, ghExit == badExit, $"github run exited {ghExit}, not {badExit}");
        Expect(problems, ghOut.Contains("::group::publish") && ghOut.Contains("::endgroup::"), "no group around the step");
        Expect(problems, ghOut.Contains("::error title=publish::"), "no error annotation");
        var markdown = File.Exists(summary) ? File.ReadAllText(summary) : "";
        Expect(problems, markdown.Contains("| step | result | time |") && markdown.Contains("| publish | fail (exit"), "step summary table missing");

        problems.ForEach(p => io.Line($"problem: {p}"));
        return problems.Count;
    }

    static void Expect(List<string> problems, bool condition, string problem)
    {
        if (!condition)
        {
            problems.Add(problem);
        }
    }

    // runs a child to the end and returns what it printed. environment entries are set on top of a
    // clean slate: agent and github variables from the machine running this must not leak in
    static (int Exit, string Stdout, string Stderr) Capture(string workingDirectory, Dictionary<string, string> environment, string[] args)
    {
        var info = new ProcessStartInfo("dotnet", args)
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var name in info.Environment.Keys.Where(IsAmbientVariable).ToArray())
        {
            info.Environment.Remove(name);
        }
        foreach (var (name, value) in environment)
        {
            info.Environment[name] = value;
        }
        using var process = Process.Start(info)!;
        var stderr = process.StandardError.ReadToEndAsync();
        var stdout = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return (process.ExitCode, stdout, stderr.Result);
    }

    static bool IsAmbientVariable(string name) =>
        name is "CLAUDECODE" or "GITHUB_ACTIONS" or "GITHUB_STEP_SUMMARY" || name.StartsWith("CODEX_", StringComparison.Ordinal);

    // an isolated hive keeps test installs out of the real template list
    static string[] HiveFlag() => ["--debug:custom-hive", Hive];

    static List<StepResult> RunAll(Step[] steps, Mode mode)
    {
        var results = new List<StepResult>();
        var failed = false;
        for (var i = 0; i < steps.Length; i++)
        {
            if (failed)
            {
                results.Add(new StepResult(steps[i], Outcome.Skipped, 0, TimeSpan.Zero));
                continue;
            }

            Report.StepStarted(steps[i], i + 1, steps.Length, mode);
            var started = Stopwatch.GetTimestamp();
            using var io = new StepIo(steps[i].Name, mode);
            var exit = steps[i].Run(io);
            var result = new StepResult(steps[i], exit == 0 ? Outcome.Passed : Outcome.Failed, exit, Stopwatch.GetElapsedTime(started), io.Finish());
            Report.StepFinished(result, mode);
            results.Add(result);
            failed = result.Outcome == Outcome.Failed;
        }
        return results;
    }
}

sealed record Options(string Target, bool Agent, bool Verbose)
{
    public static Options? Parse(string[] args)
    {
        string? target = null;
        var agent = false;
        var verbose = false;
        foreach (var arg in args)
        {
            switch (arg)
            {
                case "--agent":
                    agent = true;
                    break;
                case "--verbose":
                    verbose = true;
                    break;
                case var _ when target is null && !arg.StartsWith('-'):
                    target = arg;
                    break;
                default:
                    return null;
            }
        }
        return target is null ? null : new Options(target, agent, verbose);
    }
}

// pretty on a terminal, plain lines for agents and CI. Capture keeps child output in a log
// file and shows it only for a failed step
sealed record Mode(bool Pretty, bool Capture, bool GitHubActions)
{
    public bool Echo => !Pretty && !Capture;

    public static Mode Detect(Options options)
    {
        var github = Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true";
        var agent = options.Agent || IsAgentEnvironment() || Console.IsOutputRedirected;
        var pretty = !agent && !github;
        var capture = !pretty && !github && !options.Verbose;
        return new Mode(pretty, capture, github);
    }

    static bool IsAgentEnvironment()
    {
        if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("CLAUDECODE")))
        {
            return true;
        }

        foreach (var name in Environment.GetEnvironmentVariables().Keys)
        {
            if (name is string text && text.StartsWith("CODEX_", StringComparison.Ordinal))
            {
                return true;
            }
        }
        return false;
    }
}

sealed record Step(string Name, Func<StepIo, int> Run);

enum Outcome
{
    Passed,
    Failed,
    Skipped,
}

sealed record StepLog(string Path, int TotalLines, IReadOnlyList<string> Tail);

sealed record StepResult(Step Step, Outcome Outcome, int ExitCode, TimeSpan Elapsed, StepLog? Log = null);

// what a step prints and runs children through. on a terminal it writes straight to the console;
// otherwise every line goes to artifacts/logs/<step>.log, the tail is kept, and it echoes if asked
sealed class StepIo(string name, Mode mode) : IDisposable
{
    const int TAIL_LINES = 200;

    static readonly string Root = AppContext.GetData("EntryPointFileDirectoryPath") as string ?? Directory.GetCurrentDirectory();
    static readonly Regex AnsiEscapes = new(@"\x1b\[[0-9;?]*[ -/]*[@-~]|\x1b\][^\x07\x1b]*(\x07|\x1b\\)", RegexOptions.Compiled);

    readonly object _gate = new();
    readonly Queue<string> _tail = new();
    StreamWriter? _log;
    string? _logPath;
    int _total;

    public void Line(string text)
    {
        if (mode.Pretty)
        {
            Console.Out.WriteLine(text);
            return;
        }

        foreach (var line in text.Split('\n'))
        {
            Pump(line.TrimEnd('\r'));
        }
    }

    public int Dotnet(string workingDirectory, params string[] args)
    {
        var info = new ProcessStartInfo("dotnet", args) { WorkingDirectory = workingDirectory };
        AddVsInstallerToPath(info);
        Line($"$ dotnet {string.Join(' ', args)}");
        if (mode.Pretty)
        {
            using var inherited = Process.Start(info)!;
            inherited.WaitForExit();
            return inherited.ExitCode;
        }

        info.RedirectStandardOutput = true;
        info.RedirectStandardError = true;
        info.StandardOutputEncoding = Encoding.UTF8;
        info.StandardErrorEncoding = Encoding.UTF8;
        info.Environment["NO_COLOR"] = "1";
        using var process = Process.Start(info)!;
        process.OutputDataReceived += (_, e) => Pump(e.Data);
        process.ErrorDataReceived += (_, e) => Pump(e.Data);
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        // the no-timeout overload also waits for both streams to drain
        process.WaitForExit();
        return process.ExitCode;
    }

    public StepLog? Finish()
    {
        lock (_gate)
        {
            _log?.Flush();
            return _logPath is null ? null : new StepLog(_logPath, _total, [.. _tail]);
        }
    }

    public void Dispose() => _log?.Dispose();

    void Pump(string? line)
    {
        if (line is null)
        {
            return;
        }

        var clean = AnsiEscapes.Replace(line, "");
        lock (_gate)
        {
            if (_log is null)
            {
                _logPath = Path.Combine(Root, "artifacts", "logs", $"{name.Replace(' ', '-').Replace("(", "").Replace(")", "")}.log");
                Directory.CreateDirectory(Path.GetDirectoryName(_logPath)!);
                _log = new StreamWriter(_logPath, append: false, new UTF8Encoding(false));
            }

            _log.WriteLine(clean);
            _total++;
            _tail.Enqueue(clean);
            if (_tail.Count > TAIL_LINES)
            {
                _tail.Dequeue();
            }

            if (mode.Echo)
            {
                Console.Out.WriteLine(clean);
            }
        }
    }

    // NativeAOT linking on windows needs vswhere.exe
    static void AddVsInstallerToPath(ProcessStartInfo info)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var installer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Microsoft Visual Studio", "Installer");
        var path = info.Environment["PATH"] ?? "";
        if (Directory.Exists(installer) && !path.Contains(installer, StringComparison.OrdinalIgnoreCase))
        {
            info.Environment["PATH"] = $"{path}{Path.PathSeparator}{installer}";
        }
    }
}

static class Report
{
    const int RULE_WIDTH = 64;
    const int NAME_WIDTH = 40;
    const int RESULT_WIDTH = 9;
    const int TIME_WIDTH = 8;

    static readonly string Root = AppContext.GetData("EntryPointFileDirectoryPath") as string ?? Directory.GetCurrentDirectory();

    public static string UsageText() => string.Join('\n',
        "usage: dotnet build.cs <pack|test|ci> [--agent] [--verbose]",
        "  --agent    one plain line per step, a failing step prints its last 200 lines.",
        "             also on when CLAUDECODE or CODEX_* is set or stdout is redirected",
        "  --verbose  stream every step's output as it runs",
        "logs: artifacts/logs/<step>.log in agent mode");

    public static void Banner(Options options, int steps, Mode mode)
    {
        if (mode.Pretty)
        {
            Terminal.WriteMarkupLine($"[bold]dotnet-cli-template[/] [bold cyan]{options.Target}[/] [gray]{steps} steps[/]");
            Flush();
            return;
        }

        Console.Out.WriteLine($"dotnet-cli-template {options.Target}: {steps} {(steps == 1 ? "step" : "steps")}");
    }

    public static void StepStarted(Step step, int index, int count, Mode mode)
    {
        if (mode.Pretty)
        {
            var title = $"[{index}/{count}] {step.Name} ";
            Terminal.WriteLine();
            Terminal.WriteMarkupLine($"[bold cyan]{title}[/][gray]{new string('─', Math.Max(4, RULE_WIDTH - title.Length))}[/]");
            Flush();
            return;
        }

        if (mode.GitHubActions)
        {
            Console.Out.WriteLine($"::group::{step.Name}");
        }
    }

    public static void StepFinished(StepResult result, Mode mode)
    {
        var passed = result.Outcome == Outcome.Passed;
        if (mode.Pretty)
        {
            if (passed)
            {
                Terminal.WriteMarkupLine($"[green]✓ {Escape(result.Step.Name)}[/] [gray]{Elapsed(result.Elapsed)}[/]");
            }
            else
            {
                Terminal.WriteMarkupLine($"[bold red]✗ {Escape(result.Step.Name)} exited {result.ExitCode}[/] [gray]{Elapsed(result.Elapsed)}[/]");
            }
            Flush();
            return;
        }

        if (mode.GitHubActions)
        {
            Console.Out.WriteLine("::endgroup::");
        }

        if (passed)
        {
            Console.Out.WriteLine($"ok {result.Step.Name} {Elapsed(result.Elapsed)}");
            return;
        }

        Console.Out.WriteLine($"FAILED {result.Step.Name} {Elapsed(result.Elapsed)} (exit {result.ExitCode})");
        if (mode.Capture)
        {
            PrintTail(result);
        }

        if (mode.GitHubActions)
        {
            GitHub.Error(result);
        }
    }

    public static void Summary(Options options, List<StepResult> results, Mode mode)
    {
        var total = results.Aggregate(TimeSpan.Zero, (sum, result) => sum + result.Elapsed);
        if (mode.Pretty)
        {
            PrettySummary(results, total);
            return;
        }

        foreach (var result in results.Where(r => r.Outcome == Outcome.Skipped))
        {
            Console.Out.WriteLine($"- {result.Step.Name} skipped");
        }

        var failed = results.FirstOrDefault(r => r.Outcome == Outcome.Failed);
        if (failed is null)
        {
            Console.Out.WriteLine($"done: {options.Target} passed in {Elapsed(total)}");
            return;
        }

        Console.Out.WriteLine($"failed: {options.Target} stopped at {failed.Step.Name} (exit {failed.ExitCode}) after {Elapsed(total)}");
    }

    static void PrintTail(StepResult result)
    {
        if (result.Log is not { } log)
        {
            return;
        }

        var name = result.Step.Name;
        var shown = log.Tail.Count;
        var relative = Path.GetRelativePath(Root, log.Path).Replace('\\', '/');
        var what = shown < log.TotalLines ? $"last {shown} of {log.TotalLines} lines" : $"{shown} lines";
        Console.Out.WriteLine($"--- {name}: {what}, full log in {relative} ---");
        foreach (var line in log.Tail)
        {
            Console.Out.WriteLine(line);
        }
        Console.Out.WriteLine($"--- end {name} ---");
    }

    static void PrettySummary(List<StepResult> results, TimeSpan total)
    {
        var width = NAME_WIDTH + RESULT_WIDTH + TIME_WIDTH;
        Terminal.WriteLine();
        Terminal.WriteMarkupLine($"[bold]{"step".PadRight(NAME_WIDTH)}{"result".PadRight(RESULT_WIDTH)}{"time",TIME_WIDTH}[/]");
        Terminal.WriteMarkupLine($"[gray]{new string('─', width)}[/]");
        foreach (var result in results)
        {
            SummaryRow(result);
        }
        Terminal.WriteMarkupLine($"[gray]{new string('─', width)}[/]");
        var failed = results.Any(r => r.Outcome == Outcome.Failed);
        var color = failed ? "bold red" : "bold green";
        var passed = results.Count(r => r.Outcome == Outcome.Passed);
        Terminal.WriteMarkupLine($"[{color}]{"total".PadRight(NAME_WIDTH)}{$"{passed}/{results.Count}".PadRight(RESULT_WIDTH)}{Elapsed(total),TIME_WIDTH}[/]");
        Flush();
    }

    static void SummaryRow(StepResult result)
    {
        var name = Escape(result.Step.Name.PadRight(NAME_WIDTH));
        var time = result.Outcome == Outcome.Skipped ? "-" : Elapsed(result.Elapsed);
        var label = result.Outcome switch
        {
            Outcome.Passed => "pass",
            Outcome.Failed => "fail",
            _ => "skipped",
        };
        var color = result.Outcome switch
        {
            Outcome.Passed => "green",
            Outcome.Failed => "bold red",
            _ => "yellow",
        };
        Terminal.WriteMarkupLine($"{name}[{color}]{label.PadRight(RESULT_WIDTH)}[/][gray]{time,TIME_WIDTH}[/]");
    }

    // in XenoAtom markup a bracket is doubled
    static string Escape(string text) => text.Replace("[", "[[", StringComparison.Ordinal).Replace("]", "]]", StringComparison.Ordinal);

    public static string Elapsed(TimeSpan elapsed)
    {
        if (elapsed.TotalMinutes >= 1)
        {
            return $"{(int)elapsed.TotalMinutes}m{elapsed.Seconds:00}s";
        }
        return $"{elapsed.TotalSeconds:0.0}s";
    }

    static void Flush()
    {
        Terminal.Out.Flush();
    }
}

// github actions: an error annotation on the failing step and a markdown table on the run page
static class GitHub
{
    public static void Error(StepResult result)
    {
        var tail = result.Log?.Tail ?? [];
        var reason = tail.FirstOrDefault(line => line.Contains(": error ", StringComparison.Ordinal) || line.Contains("error:", StringComparison.Ordinal))
            ?? tail.LastOrDefault(line => line.Length > 0)
            ?? "";
        var text = $"{result.Step.Name} exited {result.ExitCode} {reason}".Trim();
        Console.Out.WriteLine($"::error title={Property(result.Step.Name)}::{Data(text.Length > 400 ? text[..400] : text)}");
    }

    public static void WriteStepSummary(Options options, List<StepResult> results)
    {
        var path = Environment.GetEnvironmentVariable("GITHUB_STEP_SUMMARY");
        if (string.IsNullOrEmpty(path))
        {
            return;
        }

        var markdown = new StringBuilder();
        markdown.AppendLine($"### dotnet-cli-template {options.Target}");
        markdown.AppendLine();
        markdown.AppendLine("| step | result | time |");
        markdown.AppendLine("|---|---|---|");
        foreach (var result in results)
        {
            var label = result.Outcome switch
            {
                Outcome.Passed => "pass",
                Outcome.Failed => $"fail (exit {result.ExitCode})",
                _ => "skipped",
            };
            var time = result.Outcome == Outcome.Skipped ? "-" : Report.Elapsed(result.Elapsed);
            markdown.AppendLine($"| {result.Step.Name} | {label} | {time} |");
        }
        var total = results.Aggregate(TimeSpan.Zero, (sum, result) => sum + result.Elapsed);
        markdown.AppendLine($"| **total** | | **{Report.Elapsed(total)}** |");
        markdown.AppendLine();
        File.AppendAllText(path, markdown.ToString());
    }

    // workflow commands are line based, so % and newlines are escaped
    static string Data(string text) => text.Replace("%", "%25").Replace("\r", "%0D").Replace("\n", "%0A");

    static string Property(string text) => Data(text).Replace(":", "%3A").Replace(",", "%2C");
}
