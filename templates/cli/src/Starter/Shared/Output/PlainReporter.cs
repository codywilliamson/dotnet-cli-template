using System.Diagnostics;

namespace Starter.Shared.Output;

// redirected output, CI logs and agents: no escape bytes, one line per step, stable prefixes.
// the `> name` line only appears with --verbose, where child output streams between it and the result.
// the run's report goes to stdout; warnings, errors and child output go to stderr
public sealed class PlainReporter(bool verbose) : IReporter
{
    public bool CanPrompt => false;

    public void Title(string title, IReadOnlyList<Fact> facts)
    {
        Console.WriteLine(Clean(title));
        foreach (var fact in facts)
        {
            Console.WriteLine($"  {Clean(fact.Label),-12} {Clean(fact.Value)}");
        }
    }

    public async Task<T> StepAsync<T>(string name, Func<StepScope, Task<T>> work)
    {
        var scope = new StepScope();
        var clock = Stopwatch.StartNew();
        if (verbose)
        {
            Console.WriteLine($"> {Clean(name)}");
        }
        try
        {
            var result = await work(scope);
            if (scope.SkipReason is { } reason)
            {
                Console.WriteLine($"- {Clean(name)} (skipped: {Clean(reason)})");
            }
            else
            {
                var detail = scope.Detail is null ? "" : $"  {Clean(scope.Detail)}";
                Console.WriteLine($"ok {Clean(name)} ({Durations.Format(clock.Elapsed)}){detail}");
            }

            foreach (var note in scope.Notes)
            {
                Console.WriteLine($"     {Clean(note)}");
            }
            return result;
        }
        catch
        {
            Console.WriteLine($"FAILED {Clean(name)} ({Durations.Format(clock.Elapsed)})");
            throw;
        }
    }

    public void Info(string message) => Console.Error.WriteLine(Clean(message));

    public void Warn(string message) => Console.Error.WriteLine($"warning: {Clean(message)}");

    public void Error(string message, string? hint)
    {
        Console.Error.WriteLine(Clean(message));
        if (hint is not null)
        {
            Console.Error.WriteLine($"  {Clean(hint)}");
        }
    }

    public void Trace(string line)
    {
        if (verbose)
        {
            Console.Error.WriteLine($"    | {Clean(line)}");
        }
    }

    public bool Confirm(string question) => false;

    public void Finish(bool success, string headline, TimeSpan elapsed) =>
        Console.WriteLine($"{(success ? "done" : "failed")}: {Clean(headline)} ({Durations.Format(elapsed)})");

    static string Clean(string text) => ControlChars.Clean(text);
}
