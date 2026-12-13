# Patterns

## Process runner

`Shared/Processes/ProcessRunner.RunAsync(file, args, ct, stdin, workingDirectory, onLine)` returns `ProcessResult(ExitCode, Stdout, Stderr)`.

- Args go through `ArgumentList`, never a shell string. Stdin is UTF-8 without a BOM.
- A missing executable returns exit `ProcessRunner.NOT_FOUND_EXIT_CODE` (127) with a message, it does not throw. Turn that into a `PrefixException` with a `fix:` hint, as `doctor` does.
- Cancelling kills the whole process tree and rethrows.
- Wire `onLine` to `run.Reporter.Trace` for streaming. On failure show `result.Tail()` (stderr first, cut to 1500 chars).
- Remote commands: pipe the script body to `ssh alias "bash -s -- 'arg'"` on stdin and single-quote each argument (`'` becomes `'\''`). Set `BatchMode=yes` and `ConnectTimeout`. Exit 255 is an ssh transport failure: retry with backoff, and only for idempotent scripts. Scripts return results as `KEY=value` stdout lines parsed strictly against `[A-Z0-9_]+=`.

## Doctor-style checks

`Features/Doctor/Checklist.CheckAsync(name, work)` runs each check as a reporter step. A failure bumps `Problems`, prints message and hint, and the rest still run. Run local checks before remote ones. End with `Failed` and "N problems".

## Config files

- Parse `.env` as `KEY=value`, optional `export ` prefix, quotes, `#` comments.
- Resolve each key as `NonEmpty(env.GetVariable(k)) ?? NonEmpty(file[k])`, collect every missing key, throw once.
- Find the project root by walking up from `env.CurrentDirectory` to a marker file. A `--root` flag overrides it.

## Locks

- A `Lock : IAsyncDisposable` built on an atomic `mkdir` holding owner JSON (token, action, by, startedAt). Dispose with `CancellationToken.None`. A token mismatch on release only warns.
- Ship an `unlock` command for stale locks and give "locked" its own exit code (in the enum and the spec).

## Idempotent steps

Write to a `.part` file, check its hash, then rename. Back up before a migration. Roll back automatically when verification fails, unless a migration already started. <!--#if (release)-->`Features/Update/FileSwap.cs` is the in-repo example of rename-with-rollback.<!--#endif-->
