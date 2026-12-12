namespace Starter.Shared.Json;

public static class UpdateStatus
{
    public const string UP_TO_DATE = "up_to_date";
    public const string AVAILABLE = "available";
    public const string UPDATED = "updated";
}

// what `update --json` prints. asset and files are null unless something was installed
public sealed record UpdateLine(string? Asset, string Current, int? Files, string Latest, string Status);
