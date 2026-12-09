using XenoAtom.Terminal;
using XenoAtom.Terminal.Backends;

namespace Starter.Tests;

// the real Terminal, pointed at a buffer with a fixed width, so pretty output can be snapshotted.
// Terminal is a process-wide static, so tests using this are [NotInParallel("console")]
sealed class FakeTerminal : IDisposable
{
    readonly InMemoryTerminalBackend _backend;

    FakeTerminal(int width)
    {
        _backend = new InMemoryTerminalBackend(new TerminalSize(width, 25), null);
        Terminal.Open(_backend, new TerminalOptions { RespectNoColor = false }, force: true);
    }

    public static FakeTerminal Open(int width) => new(width);

    // NO_COLOR is ignored here so the result does not depend on the machine running the tests

    // what the reader sees: ANSI and link escapes removed
    public string Out => Normalize.StripAnsi(_backend.GetOutText());

    public string Err => Normalize.StripAnsi(_backend.GetErrorText());

    // raw bytes, for checking that color is really there
    public string RawOut => _backend.GetOutText();

    public void Dispose() => Terminal.Close();
}
