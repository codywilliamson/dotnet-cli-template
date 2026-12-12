---
name: starter
description: Use when you need to count the files under a directory, find its largest files, or check that dotnet and git are installed, using the starter command-line tool.
---

# starter

A small native CLI. Output is built for agents: plain text with no escape codes, one JSON object with `--json`, and a one-line summary on stderr.

## Commands

- `starter stats <dir>` counts the files under a directory, adds up their size and lists the largest ones.
- `starter doctor` checks that `dotnet` and `git` are installed. Exit 1 means a check failed and the error says how to fix it. `--json` prints one object per check.
<!--#if (release)-->
- `starter update` replaces this starter with the latest GitHub release, next to the running exe. It is the only command that uses the network. `--check` only reports current and latest (exit 0 either way), `--yes` skips the question. Under an agent it needs `--yes`, otherwise exit 2. A running starter keeps the old version until restarted.
<!--#endif-->
- `starter help <command>` is the same as `starter <command> --help`: flags, examples and exit codes.
- `starter skill` prints this file.
<!--#if (mcp)-->
- `starter mcp` runs a stdio MCP server with one tool, `stats`, which takes `dir` and returns the same object as `stats --json`.
<!--#endif-->

## Flags

<!--#if (release)-->
- `--json` (stats, doctor, update) prints JSON on stdout, one object per line. Errors go to stderr as JSON.
<!--#else-->
- `--json` (stats, doctor) prints JSON on stdout, one object per line. Errors go to stderr as JSON.
<!--#endif-->
- `--limit <n>` (stats) lists the largest `n` files, default 20, `0` for all.
<!--#if (release)-->
- `--check`, `--yes`, `--force` (update). `starter update --json` prints `{"asset","current","files","latest","status"}`, status being `up_to_date`, `available` or `updated`; `asset` and `files` only when updated.
<!--#endif-->
- `--agent` forces agent output. `CLAUDECODE`, `CODEX_SANDBOX` and `CODEX_SANDBOX_NETWORK_DISABLED` env vars switch it on by itself.
- `--plain` forces plain output, `--verbose` streams child output to stderr.

## JSON shapes

`starter stats src --json`:

```json
{"dir":"src","files":312,"bytes":58123,"largest":[{"path":"a/big.cs","bytes":9120}],"truncated":true}
```

Paths are relative to `dir` and sorted by size, then path. `truncated` is true when more files exist than `--limit` showed.

`starter doctor --json` prints one line per check, then a `done` line. A failed step carries `error` and `hint`:

```json
{"event":"step","name":"dotnet","status":"ok","ms":193,"detail":"10.0.401"}
{"event":"done","ok":true,"summary":"all checks passed","ms":242}
```

Shapes only gain keys, so ignore the ones you do not know. An expected failure prints this to stderr:

```json
{"error":"directory 'nope' does not exist","hint":"try: starter stats .","exit_code":2}
```

In text mode the same failure is two lines on stderr: `starter: directory 'nope' does not exist`, then `  try: starter stats .`. The hint is a command you can run.

## Exit codes

| code | meaning |
|---|---|
| 0 | success |
<!--#if (release)-->
| 1 | a command ran and failed, for example an update that could not be verified |
<!--#else-->
| 1 | a command ran and failed |
<!--#endif-->
| 2 | usage error, the hint names the fix |
| 3 | cancelled |
| 4 | declined a confirmation |

The tool never prompts when stdin is redirected or in agent mode. A command that needs confirmation exits 2 and the hint names `--yes`.

## Examples

```sh
starter stats .
starter stats src --json
starter stats . --limit 0 --agent
starter doctor
<!--#if (release)-->
starter update --check
starter update --yes
<!--#endif-->
```
