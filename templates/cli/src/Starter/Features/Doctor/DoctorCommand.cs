using Starter.Shared;
using Starter.Shared.Output;
using Starter.Shared.Processes;

namespace Starter.Features.Doctor;

public sealed record ToolCheck(string File, string Fix);

// tools is what to check, the default is the list below
public sealed record DoctorOptions(IReadOnlyList<ToolCheck>? Tools = null);

public sealed class DoctorCommand(RunContext run)
{
    public static readonly ToolCheck[] DefaultTools =
    [
        new("dotnet", "fix: install the .NET SDK from https://dot.net"),
        new("git", "fix: install git from https://git-scm.com"),
    ];

    public async Task<ExitCode> RunAsync(DoctorOptions options, CancellationToken ct)
    {
        var reporter = run.Reporter;
        reporter.Title("doctor", [new Fact("cwd", run.Env.CurrentDirectory)]);

        var checklist = new Checklist(reporter);
        foreach (var tool in options.Tools ?? DefaultTools)
        {
            await checklist.CheckAsync(tool.File, scope => CheckToolAsync(tool, scope, ct));
        }

        var ok = checklist.Problems == 0;
        var headline = ok ? "all checks passed" : $"{Durations.Plural(checklist.Problems, "problem")} found";
        run.Summary = headline;
        reporter.Finish(ok, headline, run.Elapsed);
        return ok ? ExitCode.Success : ExitCode.Failed;
    }

    async Task CheckToolAsync(ToolCheck tool, StepScope scope, CancellationToken ct)
    {
        var result = await ProcessRunner.RunAsync(tool.File, ["--version"], ct, onLine: run.Reporter.Trace);
        if (!result.Succeeded)
        {
            throw new PrefixException($"{tool.File} is not usable: {result.Tail()}", tool.Fix);
        }

        scope.Detail = result.Stdout.Trim();
    }
}
