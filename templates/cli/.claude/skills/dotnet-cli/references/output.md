# Output

The mode table, stdout/stderr split and JSON rules are in [docs/specs/cli.md](../../../../docs/specs/cli.md#output-modes). This file is about writing the code behind them.

## Two shapes

Result commands (stats) print data. Write an `IResultWriter<T>` per mode in `Features/<Name>/<Name>Writers.cs` and pick it once with a `For(mode, ...)` switch, as `StatsWriters` does. Plain and agent share one writer, the agent footer comes from `run.Summary`, which the command sets (`run.Summary = "312 files, 56.7 MB"`).

Step commands (doctor<!--#if (release)-->, update<!--#endif-->) print progress. They only talk to `IReporter` (`StepAsync`, `Info`, `Warn`, `Error`, `Trace`, `Confirm`, `Finish`), never to `Console`. There are three implementations (pretty, plain, json) chosen in `OutputModes.Create`. A step sets `scope.Detail`, `scope.Note(...)` or `scope.Skip(reason)`. Streamed child output goes to `Trace` and shows with `--verbose` only.

JSON lines are records in `Shared/Json/` registered on `PrefixJson`. Add the record and its `[JsonSerializable]` entry together, and keep key order stable.

## Pretty style

- A step is one line: Braille spinner at 80ms while it runs, then `✓ name  1.2s  detail` or `✗ name  0.4s`. Always show the duration.
- Color carries meaning only: green pass, red fail, yellow warning, dim metadata (sizes, ages, durations), bold for the one thing to read. Align label/value rows with `{label,-12}` rather than drawing tables. A table is for a final summary of several measured steps.
- Paths and URLs are clickable with `Terminal.BeginLink` / `EndLink` (OSC 8).
- End with one headline: `✓ 312 files, 56.7 MB in 12ms`.
- `--verbose` turns live widgets off, because they fight with streamed lines.
- Every piece of user text, file name or message goes through `MarkupText.Escape` before it enters markup (`[` and `]` are doubled). In plain mode it goes through `ControlChars.Clean`.
- Fit paths with `TextFit.KeepEnd(path, width)` so nothing wraps at 40 columns.

## Formatting helpers

All in `Shared/Output/Durations.cs`: `Format` (under 1s as `NNNms`, under 60s as `N.Ns`, else `NmSSs`), `Size`, `Count`, `Plural`, `Age`. Use them, do not format numbers inline, so every command reads the same.
