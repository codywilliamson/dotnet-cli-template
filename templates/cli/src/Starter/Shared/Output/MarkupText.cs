namespace Starter.Shared.Output;

public static class MarkupText
{
    // in XenoAtom markup `[` and `]` are doubled, so user text goes through this before it is embedded.
    // control bytes are cleaned here too, so raw user text never reaches the terminal
    public static string Escape(string text) =>
        ControlChars.Clean(text).Replace("[", "[[", StringComparison.Ordinal).Replace("]", "]]", StringComparison.Ordinal);
}
