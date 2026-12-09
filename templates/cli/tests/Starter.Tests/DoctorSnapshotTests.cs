using Starter.Features.Doctor;
using Starter.Shared;
using Starter.Shared.Output;

namespace Starter.Tests;

// the failing path of doctor, with a tool that cannot exist
public class DoctorSnapshotTests
{
    static readonly ToolCheck[] Tools = [new("definitely-not-installed-9f3a", "fix: install it from https://example.com")];

    static Task<Captured> RunAsync(Func<IReporter> reporter) => InProcess.CaptureAsync(async () =>
    {
        var run = new RunContext("doctor", TestEnv.Create(stdoutRedirected: true), OutputMode.Plain, reporter());
        return (int)await new DoctorCommand(run).RunAsync(new DoctorOptions(Tools), CancellationToken.None);
    });

    [Test, NotInParallel(InProcess.CONSOLE)]
    public async Task Failing_check_in_plain_mode()
    {
        var run = await RunAsync(() => new PlainReporter(verbose: false));

        await Assert.That(run.ExitCode).IsEqualTo(1);
        await Assert.That(Normalize.Text(run.Stdout)).IsEqualTo("""
            doctor
              cwd          /work
            FAILED definitely-not-installed-9f3a (<t>)
            failed: 1 problem found (<t>)

            """.Lf());
        await Assert.That(run.Stderr.Replace("\r\n", "\n")).IsEqualTo("""
            starter: definitely-not-installed-9f3a is not usable: could not start 'definitely-not-installed-9f3a': not found on PATH
              fix: install it from https://example.com

            """.Lf());
    }

    [Test, NotInParallel(InProcess.CONSOLE)]
    public async Task Failing_check_in_json_mode_carries_error_and_hint_on_the_step_line()
    {
        var run = await RunAsync(() => new JsonReporter(verbose: false));

        await Assert.That(run.Stderr).IsEmpty();
        await Assert.That(Normalize.Json(run.Stdout)).IsEqualTo(
            """
            {"event":"step","name":"definitely-not-installed-9f3a","status":"failed","ms":0,"error":"definitely-not-installed-9f3a is not usable: could not start 'definitely-not-installed-9f3a': not found on PATH","hint":"fix: install it from https://example.com"}
            {"event":"done","ok":false,"summary":"1 problem found","ms":0}

            """.Replace("\r\n", "\n"));
    }
}
