namespace Starter.Shared.Json;

// one line per finished step in json mode. status is ok, failed or skipped
public sealed record StepLine(string Event, string Name, string Status, long Ms, string? Detail, string? Error, string? Hint);

// the last line of a step run
public sealed record DoneLine(string Event, bool Ok, string Summary, long Ms);

public static class StepEvents
{
    public const string STEP = "step";
    public const string DONE = "done";
}
