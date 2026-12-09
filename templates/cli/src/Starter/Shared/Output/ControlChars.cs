namespace Starter.Shared.Output;

// file names and user input can carry ESC and other control bytes that a terminal or log reader would act on
public static class ControlChars
{
    const char REPLACEMENT = '?';
    const char DEL = '\u007f';
    const char C1_FIRST = '\u0080';
    const char C1_LAST = '\u009f';

    // newline and tab stay, so multi-line messages still read as written
    public static string Clean(string text)
    {
        if (!text.Any(IsControl))
        {
            return text;
        }
        return string.Create(text.Length, text, static (span, source) =>
        {
            for (var i = 0; i < source.Length; i++)
            {
                span[i] = IsControl(source[i]) ? REPLACEMENT : source[i];
            }
        });
    }

    static bool IsControl(char c) =>
        c is not '\n' and not '\t' && (c < ' ' || c == DEL || c is >= C1_FIRST and <= C1_LAST);
}
