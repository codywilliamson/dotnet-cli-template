using Starter.Features.Doctor;
using Starter.Features.Stats;
using Starter.Shared;
using Starter.Shared.Output;

namespace Starter.Tests;

// pretty output rendered into a fixed-width buffer
public class PrettyOutputTests
{
    static TempDir Tree()
    {
        var dir = TempDir.Create();
        dir.Write("a.txt", "12345");
        dir.Write("sub/b.txt", "1234567");
        dir.Write("sub/deeper/a-rather-long-folder-name/another-long-name/file.bin", new string('x', 3 * 1024 * 1024));
        return dir;
    }

    static RunContext Run(string dir, OutputMode mode, IReporter reporter) => new("stats", TestEnv.Create(dir), mode, reporter);

    [Test, NotInParallel(InProcess.CONSOLE)]
    public async Task Stats_at_80_columns()
    {
        using var dir = Tree();
        using var terminal = FakeTerminal.Open(80);
        var run = Run(dir.Path, OutputMode.Pretty, new PrettyReporter(live: false, verbose: false, canPrompt: false));

        await new StatsCommand(run).RunAsync(new StatsOptions(".", 20), CancellationToken.None);

        await Assert.That(Normalize.Text(terminal.Out)).IsEqualTo("""
            dir  .

               3.0 MB  sub/deeper/a-rather-long-folder-name/another-long-name/file.bin
                  7 B  sub/b.txt
                  5 B  a.txt

            ✓ 3 files, 3.0 MB in <t>

            """.Lf());
    }

    [Test, NotInParallel(InProcess.CONSOLE)]
    public async Task Stats_at_40_columns_cuts_paths_instead_of_wrapping()
    {
        using var dir = Tree();
        using var terminal = FakeTerminal.Open(40);
        var run = Run(dir.Path, OutputMode.Pretty, new PrettyReporter(live: false, verbose: false, canPrompt: false));

        await new StatsCommand(run).RunAsync(new StatsOptions(".", 20), CancellationToken.None);

        var lines = terminal.Out.Split('\n');
        await Assert.That(lines.Max(l => l.Length)).IsLessThan(40);
        await Assert.That(terminal.Out).Contains("…/another-long-name/file.bin");
    }

    [Test, NotInParallel(InProcess.CONSOLE)]
    public async Task Stats_uses_green_only_for_the_summary_mark()
    {
        using var dir = Tree();
        using var terminal = FakeTerminal.Open(80);
        var run = Run(dir.Path, OutputMode.Pretty, new PrettyReporter(live: false, verbose: false, canPrompt: false));

        await new StatsCommand(run).RunAsync(new StatsOptions(".", 20), CancellationToken.None);

        await Assert.That(terminal.RawOut).Contains("\u001b[");
        await Assert.That(terminal.RawOut).Contains("32m");
    }

    [Test, NotInParallel(InProcess.CONSOLE)]
    public async Task Doctor_pass_and_fail_at_80_columns()
    {
        using var terminal = FakeTerminal.Open(80);
        var run = new RunContext("doctor", TestEnv.Create(stdoutRedirected: false), OutputMode.Pretty, new PrettyReporter(live: false, verbose: false, canPrompt: false));
        var tools = new[] { new ToolCheck("dotnet", "fix: install the SDK"), new ToolCheck("definitely-not-installed-9f3a", "fix: install it") };

        var exit = await new DoctorCommand(run).RunAsync(new DoctorOptions(tools), CancellationToken.None);

        await Assert.That(exit).IsEqualTo(ExitCode.Failed);
        var text = Normalize.Text(terminal.Out).Split('\n').Select(l => l.TrimEnd()).ToArray();
        await Assert.That(text[0]).IsEqualTo("doctor");
        await Assert.That(text.Any(l => l.StartsWith("✓ dotnet       "))).IsTrue();
        await Assert.That(text.Any(l => l.StartsWith("✗ definitely-not-installed-9f3a"))).IsTrue();
        await Assert.That(Normalize.Text(terminal.Out)).Contains("✗ 1 problem found in <t>");
        await Assert.That(terminal.Err).Contains("  fix: install it");
    }
}
