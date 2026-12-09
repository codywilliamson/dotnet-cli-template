namespace Starter.Shared.Output;

public static class Durations
{
    const long KB = 1024;
    const long MB = KB * 1024;
    const long GB = MB * 1024;

    public static string Format(TimeSpan elapsed) => elapsed.TotalSeconds switch
    {
        < 1 => $"{elapsed.TotalMilliseconds:0}ms",
        < 60 => $"{elapsed.TotalSeconds:0.0}s",
        _ => $"{(int)elapsed.TotalMinutes}m{elapsed.Seconds:00}s",
    };

    public static string Size(long bytes) => bytes switch
    {
        < KB => $"{bytes} B",
        < MB => $"{bytes / (double)KB:0.0} KB",
        < GB => $"{bytes / (double)MB:0.0} MB",
        _ => $"{bytes / (double)GB:0.0} GB",
    };

    // 1,234 so a big count is readable at a glance
    public static string Count(long count) => count.ToString("N0", System.Globalization.CultureInfo.InvariantCulture);

    public static string Plural(long count, string singular) => count == 1 ? $"{count} {singular}" : $"{Count(count)} {singular}s";

    public static string Age(TimeSpan age) => age.TotalMinutes switch
    {
        < 1 => "just now",
        < 60 => $"{(int)age.TotalMinutes}m ago",
        < 60 * 48 => $"{(int)age.TotalHours}h ago",
        _ => $"{(int)age.TotalDays}d ago",
    };
}
