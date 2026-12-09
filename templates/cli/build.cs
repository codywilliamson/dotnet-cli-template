#:package XenoAtom.Terminal
#:property RestorePackagesWithLockFile=false

using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using XenoAtom.Terminal;

return BuildScript.Run(args);

static class BuildScript
{
    const int EXIT_USAGE = 2;

    public static int Run(string[] args)
    {
        if (args is ["-h"] or ["--help"])
        {
            Console.Out.WriteLine(Report.UsageText());
            return 0;
        }

        var options = Options.Parse(args);
        var steps = options is null ? null : Targets.For(options);
        if (options is null || steps is null)
        {
            Console.Error.WriteLine(Report.UsageText());
            return EXIT_USAGE;
        }

        var mode = Mode.Detect(options);
        Report.Banner(options, steps.Length, mode);
        var results = Runner.RunAll(steps, mode);
        Report.Summary(options, results, mode);
        GitHub.WriteStepSummary(options, results);
        return Runner.ExitCode(results);
    }
}

sealed record Options(string Target, string? Rid, bool Agent, bool Verbose)
{
    public static Options? Parse(string[] args)
    {
        string? target = null;
        string? rid = null;
        var agent = false;
        var verbose = false;
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--rid" when i + 1 < args.Length:
                    rid = args[++i];
                    break;
                case "--agent":
                    agent = true;
                    break;
                case "--verbose":
                    verbose = true;
                    break;
                case var arg when target is null && !arg.StartsWith('-'):
                    target = arg;
                    break;
                default:
                    return null;
            }
        }
        return target is null ? null : new Options(target, rid, agent, verbose);
    }
}

// how this run talks: pretty on a terminal, plain lines for agents and CI.
// Capture hides child output in a log file and shows it only for a failed step
sealed record Mode(bool Pretty, bool Capture, bool GitHubActions)
{
    // pumped children are redirected so their lines can be logged, echoed or both
    public bool Echo => !Pretty && !Capture;

    public static Mode Detect(Options options)
    {
        var github = Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true";
        var agent = options.Agent || IsAgentEnvironment() || Console.IsOutputRedirected;
        var pretty = !agent && !github;
        // github folds each step into a group, so its full log is already tidy. --verbose always streams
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

sealed record Step(string Name, string[] Args, IReadOnlyDictionary<string, string>? Environment = null)
{
    public string CommandLine()
    {
        var env = Environment is null ? "" : string.Concat(Environment.Select(pair => $"{pair.Key}={pair.Value} "));
        return $"{env}dotnet {string.Join(' ', Args.Select(Quote))}";
    }

    static string Quote(string arg)
    {
        if (arg.Contains(' '))
        {
            return $"\"{arg}\"";
        }
        return arg;
    }
}

enum Outcome
{
    Passed,
    Failed,
    Skipped,
}

// the output of a step that was piped instead of inherited: its tail and where the whole log went
sealed record StepLog(string Path, int TotalLines, IReadOnlyList<string> Tail);

sealed record StepResult(Step Step, Outcome Outcome, int ExitCode, TimeSpan Elapsed, StepLog? Log = null);

static class Targets
{
    const string SOLUTION = "Starter.slnx";
    const string CLI = "src/Starter";
    const string UNIT_TESTS = "tests/Starter.Tests";
//#if (e2e)
    const string E2E_TESTS = "tests/Starter.E2E";
//#endif
    const string PUBLISH_DIR = "artifacts/publish";
    const string CONFIGURATION = "Release";

//#if (e2e)
    public static readonly string[] NAMES = ["restore", "build", "test", "e2e", "publish", "ci"];
//#else
    public static readonly string[] NAMES = ["restore", "build", "test", "publish", "ci"];
//#endif

    public static Step[]? For(Options options) => options.Target switch
    {
        "restore" => [Restore(locked: false)],
        "build" => [Build(noRestore: false)],
        "test" => [UnitTests(noBuild: false)],
//#if (e2e)
        "e2e" => [E2eTests(noBuild: false, exe: null)],
//#endif
        "publish" => [Publish(options.Rid)],
        "ci" => Ci(options.Rid),
        _ => null,
    };

    static Step[] Ci(string? rid) =>
    [
        Restore(locked: true),
        Build(noRestore: true),
        Publish(rid),
        UnitTests(noBuild: true),
//#if (e2e)
        E2eTests(noBuild: true, exe: PublishedExe(rid)),
//#endif
    ];

    static Step Restore(bool locked)
    {
        string[] args = ["restore", SOLUTION];
        return new("restore", locked ? [.. args, "--locked-mode"] : args);
    }

    static Step Build(bool noRestore) => new("build", WithFlag(["build", SOLUTION, "-c", CONFIGURATION], "--no-restore", noRestore));

    static Step UnitTests(bool noBuild) => new("unit", WithFlag(["test", "--project", UNIT_TESTS, "-c", CONFIGURATION], "--no-build", noBuild));
//#if (e2e)

    static Step E2eTests(bool noBuild, string? exe)
    {
        var args = WithFlag(["test", "--project", E2E_TESTS, "-c", CONFIGURATION], "--no-build", noBuild);
        return new("e2e", args, exe is null ? null : Env("STARTER_EXE", exe));
    }
//#endif

    static Step Publish(string? rid)
    {
        string[] args = ["publish", CLI, "-c", CONFIGURATION, "-o", PUBLISH_DIR];
        return new("publish", rid is null ? args : [.. args, "-r", rid]);
    }

    static string[] WithFlag(string[] args, string flag, bool enabled)
    {
        if (enabled)
        {
            return [.. args, flag];
        }
        return args;
    }
//#if (e2e)

    static Dictionary<string, string> Env(string name, string value) => new() { [name] = value };

    static string PublishedExe(string? rid)
    {
        var windows = rid is null ? OperatingSystem.IsWindows() : rid.StartsWith("win", StringComparison.Ordinal);
        return Path.GetFullPath(Path.Combine(PUBLISH_DIR, windows ? "starter.exe" : "starter"), Repo.Root);
    }
//#endif
}

static class Runner
{
    const int TAIL_LINES = 200;

    static readonly Regex AnsiEscapes = new(@"\x1b\[[0-9;?]*[ -/]*[@-~]|\x1b\][^\x07\x1b]*(\x07|\x1b\\)", RegexOptions.Compiled);

    public static List<StepResult> RunAll(Step[] steps, Mode mode)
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
            var result = mode.Pretty ? RunInherited(steps[i]) : RunPumped(steps[i], mode);
            Report.StepFinished(result, mode);
            results.Add(result);
            failed = result.Outcome == Outcome.Failed;
        }
        return results;
    }

    public static int ExitCode(List<StepResult> results)
    {
        foreach (var result in results)
        {
            if (result.Outcome == Outcome.Failed)
            {
                return result.ExitCode;
            }
        }
        return 0;
    }

    public static string LogPath(Step step) => Path.Combine(Repo.Root, "artifacts", "logs", $"{step.Name}.log");

    // a terminal: the child owns the console, so its colors and progress bars work
    static StepResult RunInherited(Step step)
    {
        var started = Stopwatch.GetTimestamp();
        using var process = Process.Start(StartInfo(step, redirect: false))!;
        process.WaitForExit();
        return new StepResult(step, OutcomeOf(process.ExitCode), process.ExitCode, Stopwatch.GetElapsedTime(started));
    }

    // no terminal: read the child line by line into a log file, keep the tail, and echo when asked
    static StepResult RunPumped(Step step, Mode mode)
    {
        var started = Stopwatch.GetTimestamp();
        var logPath = LogPath(step);
        Directory.CreateDirectory(Path.GetDirectoryName(logPath)!);
        using var log = new StreamWriter(logPath, append: false, new UTF8Encoding(false));
        var tail = new Queue<string>();
        var gate = new object();
        var total = 0;

        void OnLine(string? line)
        {
            if (line is null)
            {
                return;
            }

            var clean = AnsiEscapes.Replace(line, "");
            lock (gate)
            {
                log.WriteLine(clean);
                total++;
                tail.Enqueue(clean);
                if (tail.Count > TAIL_LINES)
                {
                    tail.Dequeue();
                }

                if (mode.Echo)
                {
                    Console.Out.WriteLine(clean);
                }
            }
        }

        using var process = Process.Start(StartInfo(step, redirect: true))!;
        process.OutputDataReceived += (_, e) => OnLine(e.Data);
        process.ErrorDataReceived += (_, e) => OnLine(e.Data);
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        // the no-timeout overload also waits for both streams to drain
        process.WaitForExit();
        lock (gate)
        {
            log.Flush();
            return new StepResult(step, OutcomeOf(process.ExitCode), process.ExitCode, Stopwatch.GetElapsedTime(started), new StepLog(logPath, total, [.. tail]));
        }
    }

    static Outcome OutcomeOf(int exitCode) => exitCode == 0 ? Outcome.Passed : Outcome.Failed;

    static ProcessStartInfo StartInfo(Step step, bool redirect)
    {
        var info = new ProcessStartInfo("dotnet", step.Args) { WorkingDirectory = Repo.Root };
        if (redirect)
        {
            info.RedirectStandardOutput = true;
            info.RedirectStandardError = true;
            info.StandardOutputEncoding = Encoding.UTF8;
            info.StandardErrorEncoding = Encoding.UTF8;
            info.Environment["NO_COLOR"] = "1";
        }
        ChildPath.Apply(info);
        if (step.Environment is not null)
        {
            foreach (var (name, value) in step.Environment)
            {
                info.Environment[name] = value;
            }
        }
        return info;
    }
}

static class ChildPath
{
    const string VS_INSTALLER = @"Microsoft Visual Studio\Installer";

    public static void Apply(ProcessStartInfo info)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var installer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), VS_INSTALLER);
        var path = info.Environment["PATH"] ?? "";
        if (Directory.Exists(installer) && !path.Contains(installer, StringComparison.OrdinalIgnoreCase))
        {
            info.Environment["PATH"] = $"{path}{Path.PathSeparator}{installer}";
        }
    }
}

static class Repo
{
    public static readonly string Root = AppContext.GetData("EntryPointFileDirectoryPath") as string ?? Directory.GetCurrentDirectory();
}

static class Report
{
    const int RULE_WIDTH = 64;
    const int NAME_WIDTH = 16;
    const int RESULT_WIDTH = 9;
    const int TIME_WIDTH = 8;

    public static string UsageText() => string.Join('\n',
        "usage: dotnet build.cs <target> [--rid <rid>] [--agent] [--verbose]",
        $"targets: {string.Join(", ", Targets.NAMES)}",
        "  --rid <rid>  publish for a runtime identifier",
        "  --agent      one plain line per step, a failing step prints its last 200 lines.",
        "               also on when CLAUDECODE or CODEX_* is set or stdout is redirected",
        "  --verbose    stream every step's output as it runs",
        "logs: artifacts/logs/<step>.log in agent mode");

    public static void Banner(Options options, int steps, Mode mode)
    {
        var rid = options.Rid is null ? "" : $" --rid {options.Rid}";
        if (mode.Pretty)
        {
            Terminal.WriteMarkupLine($"[bold]Starter[/] [bold cyan]{options.Target}[/][gray]{rid}[/]");
            Flush();
            return;
        }

        Console.Out.WriteLine($"Starter {options.Target}{rid}: {steps} {(steps == 1 ? "step" : "steps")}");
    }

    public static void StepStarted(Step step, int index, int count, Mode mode)
    {
        if (mode.Pretty)
        {
            var title = $"[{index}/{count}] {step.Name} ";
            Terminal.WriteLine();
            Terminal.WriteMarkupLine($"[bold cyan]{title}[/][gray]{new string('─', Math.Max(4, RULE_WIDTH - title.Length))}[/]");
            Terminal.WriteMarkupLine($"[gray]$[/] {step.CommandLine()}");
            Flush();
            return;
        }

        if (mode.GitHubActions)
        {
            Console.Out.WriteLine($"::group::{step.Name}");
        }

        if (mode.Echo)
        {
            Console.Out.WriteLine($"$ {step.CommandLine()}");
        }
    }

    public static void StepFinished(StepResult result, Mode mode)
    {
        var passed = result.Outcome == Outcome.Passed;
        if (mode.Pretty)
        {
            if (passed)
            {
                Terminal.WriteMarkupLine($"[green]✓ {result.Step.Name}[/] [gray]{Elapsed(result.Elapsed)}[/]");
            }
            else
            {
                Terminal.WriteMarkupLine($"[bold red]✗ {result.Step.Name} exited {result.ExitCode}[/] [gray]{Elapsed(result.Elapsed)}[/]");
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

    // what an agent needs to fix the failure without opening the log
    static void PrintTail(StepResult result)
    {
        if (result.Log is not { } log)
        {
            return;
        }

        var name = result.Step.Name;
        var shown = log.Tail.Count;
        var relative = Path.GetRelativePath(Repo.Root, log.Path).Replace('\\', '/');
        var what = shown < log.TotalLines ? $"last {shown} of {log.TotalLines} lines" : $"{shown} lines";
        Console.Out.WriteLine($"$ {result.Step.CommandLine()}");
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
        Terminal.WriteMarkupLine($"[{color}]{"total".PadRight(NAME_WIDTH + RESULT_WIDTH)}{Elapsed(total),TIME_WIDTH}[/]");
        Flush();
    }

    static void SummaryRow(StepResult result)
    {
        var name = result.Step.Name.PadRight(NAME_WIDTH);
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
        var line = Reason(result);
        Console.Out.WriteLine($"::error title={Property(result.Step.Name)}::{Data(line)}");
    }

    public static void WriteStepSummary(Options options, List<StepResult> results)
    {
        var path = Environment.GetEnvironmentVariable("GITHUB_STEP_SUMMARY");
        if (string.IsNullOrEmpty(path))
        {
            return;
        }

        var markdown = new StringBuilder();
        markdown.AppendLine($"### Starter {options.Target}");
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

    // the first compiler or test error in the output, else its last line, else just the exit code
    static string Reason(StepResult result)
    {
        var tail = result.Log?.Tail ?? [];
        var error = tail.FirstOrDefault(line => line.Contains(": error ", StringComparison.Ordinal) || line.Contains("error:", StringComparison.Ordinal))
            ?? tail.LastOrDefault(line => line.Length > 0)
            ?? "";
        var text = $"{result.Step.CommandLine()} exited {result.ExitCode} {error}".Trim();
        return text.Length > 400 ? text[..400] : text;
    }

    // workflow commands are line based, so % and newlines are escaped
    static string Data(string text) => text.Replace("%", "%25").Replace("\r", "%0D").Replace("\n", "%0A");

    static string Property(string text) => Data(text).Replace(":", "%3A").Replace(",", "%2C");
}
