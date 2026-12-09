using System.Diagnostics;
using System.Text.Json;
using Starter.Shared.Json;

namespace Starter.Shared.Output;

// json mode for step tools: one object per finished step on stdout, then a done line.
// errors are already in the failed step line, so Error stays quiet instead of repeating them
public sealed class JsonReporter(bool verbose) : IReporter
{
    public bool CanPrompt => false;

    public void Title(string title, IReadOnlyList<Fact> facts)
    {
    }

    public async Task<T> StepAsync<T>(string name, Func<StepScope, Task<T>> work)
    {
        var scope = new StepScope();
        var clock = Stopwatch.StartNew();
        try
        {
            var result = await work(scope);
            var status = scope.SkipReason is null ? "ok" : "skipped";
            WriteStep(new StepLine(StepEvents.STEP, name, status, clock.ElapsedMilliseconds, scope.SkipReason ?? scope.Detail, null, null));
            return result;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            WriteStep(new StepLine(StepEvents.STEP, name, "failed", clock.ElapsedMilliseconds, null, e.Message, (e as PrefixException)?.Hint));
            throw;
        }
    }

    public void Info(string message) => Console.Error.WriteLine(message);

    public void Warn(string message) => Console.Error.WriteLine($"warning: {message}");

    public void Error(string message, string? hint)
    {
    }

    public void Trace(string line)
    {
        if (verbose)
        {
            Console.Error.WriteLine(line);
        }
    }

    public bool Confirm(string question) => false;

    public void Finish(bool success, string headline, TimeSpan elapsed) =>
        Console.Out.WriteLine(JsonSerializer.Serialize(new DoneLine(StepEvents.DONE, success, headline, (long)elapsed.TotalMilliseconds), PrefixJson.Readable.DoneLine));

    static void WriteStep(StepLine line) =>
        Console.Out.WriteLine(JsonSerializer.Serialize(line, PrefixJson.Readable.StepLine));
}
