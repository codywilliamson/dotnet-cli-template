---
name: dotnet-cli
description: Use when adding or changing a command, output, exit codes, tests, build script or publishing in this CLI.
---

# Changing Starter

Starter is a NativeAOT CLI built on `XenoAtom.CommandLine` and `XenoAtom.Terminal`. This skill is the how. The rules themselves live elsewhere and are not repeated here:

- [AGENTS.md](../../../AGENTS.md): layout, agent mode, stdout/stderr split, AOT warnings, lock files, the loop.
- [docs/specs/cli.md](../../../docs/specs/cli.md): commands, flags, output modes, JSON shapes, error text, prompts, exit codes. Behavior and spec change in the same commit.
- [docs/decisions.md](../../../docs/decisions.md): settled choices. Read before reopening one.

## Add a command

1. `src/Starter/Features/<Name>/<Name>Command.cs`: `sealed class XCommand(RunContext run)` with `Task<ExitCode> RunAsync(XOptions options, CancellationToken ct)` and a positional `sealed record XOptions(...)`. Copy `Features/Stats` (result shape) or `Features/Doctor` (steps shape).
2. Wire it in `Cli/PrefixApp.cs` through `Define(...)`. Option values live in locals the lambdas capture, positionals in a `List<string>`. `Define` adds `--agent`, `--plain`, `--verbose` and, with `json: true`, `--json`. Do not add them by hand.
3. Validate in the command or in a parse helper like `ParseLimit`, before any work, and throw `PrefixException.Usage(message, hint)`.
4. Add examples for it to `Cli/HelpText.cs` (`CommandExamples` and `RootExamples`).
5. Put the exit codes, flags and output in `docs/specs/cli.md`, and the command in `skills/starter/SKILL.md` (the usage skill agents call the exe with, a different file from this one).
6. Add tests, see [references/testing.md](references/testing.md). Run `dotnet build.cs ci`.

Output shape (result writers or reporter steps, pretty style, formatting helpers): [references/output.md](references/output.md).
<!--#if (mcp)-->

To expose a command to agents over MCP, add a `Tool` to `McpTools.Definitions`, a `case` in `McpTools.Call`, and an args record in `Mcp/` with `[Description]` on each property (`ToolSchema` turns it into the input schema). Register the record in `McpJson`. Bad arguments are `InvalidParams`, not exit codes. Cover it in `tests/Starter.E2E/Mcp/McpTests.cs`.
<!--#endif-->

## Inputs

- Features take cwd, env vars, the clock and stdin state from `RunContext.Env` (`CliEnvironment`). Tests build one with `TestEnv.Create(...)`, so a feature that reads `Console` or `Environment` directly cannot be tested.
- Config, when a command needs it: process env wins over `.env`, an empty value counts as missing, and every missing key is collected into one `missing config: A, B` error with the hint `set them in .env or the environment`. Load it lazily so `doctor` can report a broken config as a failed check instead of crashing.

## Errors and exit codes

- Expected failures throw `PrefixException` (message, hint, `ExitCode`). `PrefixApp.Execute` is the single error boundary: it prints the error in the current mode and returns the code. Do not catch and print elsewhere. A stack trace means a bug.
- Message lowercase, naming the bad value (`directory 'nope' does not exist`). Hint is a literal next command (`try: ...`) or a repair (`fix: ...`).
- `ExitCode` is `Success`, `Failed`, `Usage`, `Aborted`, `Declined`. The parser reports bad args as 1 and `PrefixApp` maps that to 2, so only commands decide a real 1. A new code goes in the enum and the spec table together.
- Side effects such as notifications never change the exit code.

## Safety (destructive or remote commands)

- Ask with `run.Confirm(question, yes)`. It skips on `--yes`, throws a usage error naming `--yes` when it cannot prompt, and throws exit `Declined` when the answer is no. Declining is not a failure.
- A `plan` or `--dry-run` path calls the same inspection method as `apply` and then stops, so the two cannot drift.
- Ctrl+c: the first cancels the token from `Program.cs` so the current step finishes, the second kills the process. Take the `CancellationToken` everywhere and let `OperationCanceledException` reach the boundary (exit `Aborted`).
- Locks and leases are `await using`. Release them with `CancellationToken.None`, or a cancelled run leaves them held. Steps must be idempotent so a re-run resumes.
- Child processes go through `ProcessRunner.RunAsync`: argv only, no shell, tree kill on cancel. Recipes for it, remote scripts, locks and `doctor` checks: [references/patterns.md](references/patterns.md).

## Help

`--help` is one dense screen: usage, flags, two real examples, the exit codes line. Agents read it, so every example must paste and run as written.

## Packages and build

- Versions live only in `Directory.Packages.props`. Csprojs carry `PackageReference` without a version.
- After adding or bumping one, run `dotnet build.cs restore` to rewrite the lock files and commit them. `ci` restores with `--locked-mode`, so a stale lock file fails CI.
- A package is accepted only after `dotnet build.cs publish` shows zero IL2xxx/IL3xxx warnings (warnings are errors). Fix by removing reflection, never by suppressing.
- Details on `build.cs`, props files and `.editorconfig` rules that break the build: [references/build.md](references/build.md).
<!--#if (e2e)-->

## E2E

`tests/Starter.E2E` runs the published exe and enforces the spec: every command in `--help` must appear in `skills/starter/SKILL.md`, plain output has no ESC bytes, every documented exit code is asserted. A new command or exit code needs a case there, run through `PrefixProcess`.
<!--#endif-->
