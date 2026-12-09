using System.Text.RegularExpressions;

namespace Starter.Tests;

// turns timings and tool versions into placeholders so a snapshot is the same on every machine
static partial class Normalize
{
    [GeneratedRegex(@"\b\d+(\.\d)?(ms|s)\b|\b\d+m\d\ds\b")]
    private static partial Regex Duration();

    [GeneratedRegex(@"""ms"":\d+")]
    private static partial Regex JsonMs();

    [GeneratedRegex(@"""detail"":""[^""]*""")]
    private static partial Regex JsonDetail();

    [GeneratedRegex(@"^(ok \S+ \(<t>\))  .*$", RegexOptions.Multiline)]
    private static partial Regex PlainDetail();

    [GeneratedRegex(@"\x1b\[[0-9;?]*[A-Za-z]|\x1b\]8;[^\x07\x1b]*(\x07|\x1b\\)")]
    private static partial Regex Ansi();

    // raw string literals take the line endings of the machine that compiled them, output is compared as lf
    public static string Lf(this string text) => text.Replace("\r\n", "\n");

    public static string Text(string text)
    {
        var lines = Duration().Replace(text.Replace("\r\n", "\n"), "<t>");
        return PlainDetail().Replace(lines, "$1  <version>");
    }

    public static string Json(string text) =>
        JsonDetail().Replace(JsonMs().Replace(text.Replace("\r\n", "\n"), "\"ms\":0"), "\"detail\":\"<version>\"");

    public static string StripAnsi(string text) => Ansi().Replace(text.Replace("\r\n", "\n"), "");
}
