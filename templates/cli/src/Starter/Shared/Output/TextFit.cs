namespace Starter.Shared.Output;

// keeps one line inside the terminal width so a long path never wraps into the next row
public static class TextFit
{
    const string ELLIPSIS = "…";
    const int MIN_WIDTH = 8;

    // paths read best from the right, the file name is the part that matters
    public static string KeepEnd(string text, int width)
    {
        var max = Math.Max(MIN_WIDTH, width);
        return text.Length <= max ? text : ELLIPSIS + text[^(max - 1)..];
    }

    public static string KeepStart(string text, int width)
    {
        var max = Math.Max(MIN_WIDTH, width);
        return text.Length <= max ? text : text[..(max - 1)] + ELLIPSIS;
    }
}
