using Starter.Features.Stats;
using Starter.Shared.Output;

namespace Starter.Tests;

// a hostile file name or typo must not put escape bytes into plain output
public class ControlCharsTests
{
    const char ESCAPE = '\u001b';

    [Test]
    public async Task Clean_replaces_control_bytes_and_keeps_newlines_and_text()
    {
        await Assert.That(ControlChars.Clean("a\u001b[31mb\u007f\u009bc\r")).IsEqualTo("a?[31mb??c?");
        await Assert.That(ControlChars.Clean("line one\n\tline two é")).IsEqualTo("line one\n\tline two é");
    }

    [Test, NotInParallel(InProcess.CONSOLE)]
    public async Task Stats_plain_output_has_no_escape_byte_for_a_hostile_path()
    {
        var result = new StatsResult("d\u001b[2Jir", 1, 5, [new FileEntry("evil\u001b]0;pwned\u0007.txt", 5)], false);
        var run = await InProcess.CaptureAsync(() =>
        {
            new StatsPlainWriter().Write(result, TimeSpan.Zero);
            return Task.FromResult(0);
        });

        await Assert.That(run.Stdout.Contains(ESCAPE)).IsFalse();
        await Assert.That(run.Stdout).Contains("file 5 evil?]0;pwned?.txt");
    }

    [Test, NotInParallel(InProcess.CONSOLE)]
    public async Task Plain_error_has_no_escape_byte_for_hostile_input()
    {
        var run = await InProcess.RunAsync(TestEnv.Create(Path.GetTempPath(), stdoutRedirected: true), "stats", "no\u001b[31mpe");

        await Assert.That(run.ExitCode).IsEqualTo(2);
        await Assert.That(run.Stderr.Contains(ESCAPE)).IsFalse();
    }
}
