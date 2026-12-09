using Starter.Cli;

namespace Starter.Tests;

public sealed record Captured(int ExitCode, string Stdout, string Stderr);

// runs code in this process with Console redirected, so output tests need no native exe.
// Console is global, so every test that uses this is [NotInParallel("console")]
static class InProcess
{
    public const string CONSOLE = "console";

    public static Task<Captured> RunAsync(CliEnvironment env, params string[] args) =>
        CaptureAsync(async () => (int)await new PrefixApp(env, CancellationToken.None).RunAsync(args));

    // TUnit warns that swapping the writers can break its own logging; they are put back in the finally
#pragma warning disable TUnit0055
    public static async Task<Captured> CaptureAsync(Func<Task<int>> action)
    {
        var originalOut = Console.Out;
        var originalError = Console.Error;
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        Console.SetOut(stdout);
        Console.SetError(stderr);
        try
        {
            var exit = await action();
            return new Captured(exit, stdout.ToString(), stderr.ToString());
        }
        finally
        {
            Console.SetOut(originalOut);
            Console.SetError(originalError);
        }
    }
#pragma warning restore TUnit0055
}
