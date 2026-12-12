namespace Starter.Tests;

// plain and json output of every command, as the exact text an agent or a log would see
public class OutputSnapshotTests
{
    static TempDir Tree()
    {
        var dir = TempDir.Create();
        dir.Write("a.txt", "12345");
        dir.Write("sub/b.txt", "1234567");
        dir.Write("sub/deeper/c.bin", new string('x', 2048));
        return dir;
    }

    [Test, NotInParallel(InProcess.CONSOLE)]
    public async Task Stats_plain()
    {
        using var dir = Tree();
        var run = await InProcess.RunAsync(TestEnv.Create(dir.Path, stdoutRedirected: true), "stats", ".");

        await Assert.That(run.ExitCode).IsEqualTo(0);
        await Assert.That(run.Stderr).IsEmpty();
        await Assert.That(run.Stdout.Replace("\r\n", "\n")).IsEqualTo("""
            dir .
            files 3
            bytes 2060
            file 2048 sub/deeper/c.bin
            file 7 sub/b.txt
            file 5 a.txt

            """.Lf());
    }

    [Test, NotInParallel(InProcess.CONSOLE)]
    public async Task Stats_json()
    {
        using var dir = Tree();
        var run = await InProcess.RunAsync(TestEnv.Create(dir.Path, stdoutRedirected: true), "stats", ".", "--json");

        await Assert.That(run.ExitCode).IsEqualTo(0);
        await Assert.That(run.Stdout.Replace("\r\n", "\n")).IsEqualTo(
            """{"dir":".","files":3,"bytes":2060,"largest":[{"path":"sub/deeper/c.bin","bytes":2048},{"path":"sub/b.txt","bytes":7},{"path":"a.txt","bytes":5}],"truncated":false}""" + "\n");
    }

    [Test, NotInParallel(InProcess.CONSOLE)]
    public async Task Stats_truncated_says_how_to_get_the_rest()
    {
        using var dir = Tree();
        var run = await InProcess.RunAsync(TestEnv.Create(dir.Path, stdoutRedirected: true), "stats", ".", "--limit", "1", "--agent");

        await Assert.That(Normalize.Text(run.Stderr)).IsEqualTo("""
            showing 1 of 3 files, pass --limit 0 for all
            stats: 3 files, 2.0 KB, <t>

            """.Lf());
    }

    [Test, NotInParallel(InProcess.CONSOLE)]
    public async Task Error_is_one_line_and_a_next_command()
    {
        var run = await InProcess.RunAsync(TestEnv.Create(Path.GetTempPath(), stdoutRedirected: true), "stats", "nope");

        await Assert.That(run.ExitCode).IsEqualTo(2);
        await Assert.That(run.Stdout).IsEmpty();
        await Assert.That(run.Stderr.Replace("\r\n", "\n")).IsEqualTo("""
            starter: directory 'nope' does not exist
              try: starter stats .

            """.Lf());
    }

    [Test, NotInParallel(InProcess.CONSOLE)]
    public async Task Error_in_json_mode_is_json_on_stderr()
    {
        var run = await InProcess.RunAsync(TestEnv.Create(Path.GetTempPath(), stdoutRedirected: true), "stats", "nope", "--json");

        await Assert.That(run.ExitCode).IsEqualTo(2);
        await Assert.That(run.Stdout).IsEmpty();
        await Assert.That(run.Stderr.Replace("\r\n", "\n")).IsEqualTo(
            """{"error":"directory 'nope' does not exist","hint":"try: starter stats .","exit_code":2}""" + "\n");
    }

    [Test, NotInParallel(InProcess.CONSOLE)]
    public async Task Doctor_plain()
    {
        var run = await InProcess.RunAsync(TestEnv.Create(stdoutRedirected: true), "doctor");

        await Assert.That(run.ExitCode).IsEqualTo(0);
        await Assert.That(Normalize.Text(run.Stdout)).IsEqualTo("""
            doctor
              cwd          /work
            ok dotnet (<t>)  <version>
            ok git (<t>)  <version>
            done: all checks passed (<t>)

            """.Lf());
    }

    [Test, NotInParallel(InProcess.CONSOLE)]
    public async Task Doctor_json()
    {
        var run = await InProcess.RunAsync(TestEnv.Create(stdoutRedirected: true), "doctor", "--json");

        await Assert.That(run.ExitCode).IsEqualTo(0);
        await Assert.That(Normalize.Json(run.Stdout)).IsEqualTo(
            """
            {"event":"step","name":"dotnet","status":"ok","ms":0,"detail":"<version>"}
            {"event":"step","name":"git","status":"ok","ms":0,"detail":"<version>"}
            {"event":"done","ok":true,"summary":"all checks passed","ms":0}

            """.Replace("\r\n", "\n"));
    }

    [Test, NotInParallel(InProcess.CONSOLE)]
    public async Task Version_has_the_rid()
    {
        var run = await InProcess.RunAsync(TestEnv.Create(stdoutRedirected: true), "--version");

        await Assert.That(run.Stdout.Trim()).Matches(@"^0\.0\.0 \([a-z0-9.-]+\)$");
    }

    [Test, NotInParallel(InProcess.CONSOLE)]
    [Arguments("stats")]
    [Arguments("doctor")]
//#if (release)
    [Arguments("update")]
//#endif
    public async Task Every_command_help_ends_with_examples_and_exit_codes(string command)
    {
        var run = await InProcess.RunAsync(TestEnv.Create(stdoutRedirected: true), command, "--help");
        var text = run.Stdout.Replace("\r\n", "\n");

        await Assert.That(text).Contains($"Examples:\n  starter {command}");
        await Assert.That(text.TrimEnd()).EndsWith("Exit codes: 0 ok, 1 failed, 2 usage, 3 cancelled, 4 declined");
    }
}
