# Tests

`dotnet build.cs ci` is the judge, see [AGENTS.md](../../../../AGENTS.md#the-loop). This file is about what to write.

## Unit tests (`tests/Starter.Tests`, TUnit)

- Assertions are `await Assert.That(x).IsEqualTo(y)`. The project runs with `dotnet test --project tests/Starter.Tests -c Release` (Microsoft.Testing.Platform).
- Test pure logic: parsing, mode detection (`OutputModesTests`), planners, formatting. Glue is not unit tested.
- Run commands through `InProcess.RunAsync(TestEnv.Create(dir.Path, stdoutRedirected: true), "stats", ".")`, which captures stdout, stderr and the exit code with no native exe. Console is global, so mark these `[NotInParallel(InProcess.CONSOLE)]`.
- Snapshot the exact plain and json text (`OutputSnapshotTests`). Pretty output renders into `FakeTerminal.Open(width)`, at a narrow width too.
- Prefer a real tool in a temp dir over a mock: `TempDir.Create()`, `dir.Write("a/b.txt", "...")`, dispose at the end. `ProcessRunnerTests` runs real processes.
- When a prerequisite is missing call `Skip.Test(reason)` so the test is reported as skipped, never silently green.
- Time comes from `CliEnvironment.Clock`, so tests pass a fake `TimeProvider`.
<!--#if (e2e)-->

## E2E (`tests/Starter.E2E`)

- `NativeExe` publishes once per session to `artifacts/e2e`, or uses the exe named by `STARTER_EXE` (which `build.cs ci` sets). Tests call `PrefixProcess.RunAsync(args...)` and get `ExitCode`, `Stdout`, `StdoutBytes`, `Stderr`.
- `PrefixProcess` strips agent env vars, so a suite run under an agent still tests the mode you ask for. Pass `agent: true` for agent mode.
- Assert the exit code of every documented path, snapshot every mode, and assert plain mode has zero ESC bytes in `StdoutBytes`.
<!--#if (mcp)-->
- MCP runs JSON-RPC over stdio: initialize, `tools/list`, an unknown tool returns `-32602`, closing stdin exits 0. See `Mcp/McpTests.cs`.
<!--#endif-->
- Build fixtures in temp dirs (`TempTree`): unicode names, long paths, symlinks and unreadable dirs where they matter.
<!--#endif-->

## Evals

When the output's quality matters (ranking, matching) rather than its correctness, add a console app with a `queries.json` and a committed `baseline.json`, and fail when the score drops below the baseline. Add it as a `build.cs` target.
