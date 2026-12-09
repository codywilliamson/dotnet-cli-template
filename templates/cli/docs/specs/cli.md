# CLI spec

Reference for every command, flag and output mode. Behavior described here is the contract the tests check. When behavior and spec disagree, fix one of them in the same change.

## Commands

| command | does |
|---|---|
| `starter stats <dir>` | Count the files under a directory, add up their size and list the largest. |
| `starter doctor` | Check that `dotnet` and `git` are installed, with a fix for each failure. Add `--json` for one line per check. |
<!--#if (mcp)-->
| `starter mcp` | Run the stdio MCP server. |
<!--#endif-->
| `starter skill` | Print the agent skill (`skills/starter/SKILL.md`, embedded in the exe) to stdout. |
| `starter help [command]` | The same text as `starter <command> --help`. |

## Flags

| flag | commands | meaning |
|---|---|---|
| `--limit <n>` | `stats` | List the largest `n` files. Default 20, `0` for all. Anything else is a usage error. |
| `--json` | `stats`, `doctor` | JSON on stdout, one object per line. Errors go to stderr as JSON. |
| `--agent` | all | Force agent mode, even without an agent env var. |
| `--plain` | all | Plain output even on a terminal. |
| `--verbose` | all | Show child process output on stderr and turn live widgets off. |
| `--help` | all | One screen: usage, flags, examples and the exit codes. Every command has its own examples. |
| `--version` | root | Print the version and the runtime identifier: `0.1.0 (win-x64)`. The first word is the version. |

## Output modes

| mode | when | shape |
|---|---|---|
| json | `--json` | One JSON object per line, snake_case keys, sorted, relative paths. |
| plain | `--plain`, `CI` set, or stdout redirected | No escape bytes, stable line prefixes, no live widgets. |
| agent | `--agent`, or an agent env var: `CLAUDECODE`, `CODEX_SANDBOX`, `CODEX_SANDBOX_NETWORK_DISABLED` | Plain output, never prompts, plus one summary line on stderr. |
| pretty | everything else (a terminal) | Aligned columns, humanized sizes, counts and times, a spinner per step, clickable paths (OSC 8). `NO_COLOR` drops color. |

The first match wins, in this order: `--json`, `--plain`, agent flag or env var, `CI` or redirected stdout, pretty. Only pretty mode may start live widgets.

Results go to stdout. Progress, warnings, errors and the agent footer go to stderr.

### Pretty output

Color carries meaning and nothing else: green for a pass, red for a failure, yellow for a warning, dim for secondary data (sizes, times, labels). Sizes right-align in one column, counts get thousands separators, and every run ends with one summary line: `✓ 312 files, 56.7 MB in 12ms` for `stats`, `✓ all checks passed in 268ms` for `doctor`. Paths are cut from the left (`…/deeper/file.bin`) to fit the terminal width, so nothing wraps at 40 columns. The unit tests render both commands into a fixed-width in-memory terminal (`FakeTerminal`) and compare the text.

### Plain and agent output

`stats` prints `dir <path>`, `files <n>`, `bytes <n>`, then one `file <bytes> <relative path>` line per listed file, largest first. Steps print one line each: `ok name (1.2s)  detail`, `- name (skipped: why)` or `FAILED name (0.4s)`, and a final `done:` or `failed:` line. With `--verbose` a `> name` line comes first so child output streamed to stderr has a header.

Agent mode adds one footer line on stderr, always last: `stats: 1234 files, 56.7 MB, 12ms`. When a list was cut short, stderr also says how to get the rest: `showing 20 of 312 files, pass --limit 0 for all`.

### JSON shapes

`stats --json` prints one object. Paths are relative to `dir`, which is the argument as given. `largest` is sorted by `bytes` descending, then `path`. `truncated` is true when more files exist than `--limit` listed.

```json
{"dir":"src","files":312,"bytes":58123,"largest":[{"path":"a/big.cs","bytes":9120}],"truncated":true}
```

`doctor --json` prints one `step` object per check, then one `done` object. `ms` is the elapsed time. A failed step carries `error` and `hint` and the run exits 1. `detail` and `hint` are omitted when empty.

```json
{"event":"step","name":"dotnet","status":"ok","ms":193,"detail":"10.0.401"}
{"event":"step","name":"git","status":"failed","ms":2,"error":"git is not usable: could not start 'git': not found on PATH","hint":"fix: install git from https://git-scm.com"}
{"event":"done","ok":false,"summary":"1 problem found","ms":196}
```

Keys keep the order shown and apostrophes are written as is, not escaped as `'`. There is no `schema_version` field: a shape only ever gains keys, never loses or renames one, and a breaking change bumps the major version of the tool and is recorded in `docs/decisions.md`. Read what you need and ignore the rest.

In json mode an expected failure prints this to stderr instead of text. `hint` is omitted when there is none.

```json
{"error":"directory 'nope' does not exist","hint":"try: starter stats .","exit_code":2}
```

Errors from the argument parser itself (a missing positional, an unknown flag) are text on stderr, still exit 2.

### Errors

Text mode prints `starter: message` to stderr, naming the value that was wrong, then one indented line with the hint. The hint carries its own label: `try: starter stats .` is a literal next command, `fix: install git from https://git-scm.com` says how to repair a missing tool. A failed `doctor` check prints its message and fix the same way.

### Prompts

Nothing blocks on input. A command that needs confirmation (`RunContext.Confirm`) asks only on a terminal. With redirected stdin or in agent mode it exits 2 with the hint `try: starter <command> --yes`. Declining on a terminal exits 4. The example commands do not need confirmation, so no end-to-end test covers this path, and `RunContextTests` covers it as a unit.

## Exit codes

| code | meaning |
|---|---|
| 0 | Success. |
| 1 | A command ran and failed, for example a `doctor` check. |
| 2 | Usage error: bad arguments, unknown command, a directory that does not exist, a missing `--yes`. |
| 3 | Cancelled with ctrl+c. |
| 4 | Declined a confirmation. |

## Agent skill

`skills/starter/SKILL.md` teaches an agent when to use the tool, the commands, the JSON shapes and the exit codes. `starter skill` prints it, so `starter skill > ~/.claude/skills/starter/SKILL.md` installs it. <!--#if (e2e)-->An e2e test fails when a command listed in `--help` is missing from the skill.<!--#endif-->
<!--#if (mcp)-->

## MCP

`starter mcp` serves MCP over stdio with hand-written handlers on `ModelContextProtocol.Core`. It exits 0 when stdin closes.

| tool | arguments | returns |
|---|---|---|
| `stats` | `dir` (required) | The same object as `stats --json`, as structured content, plus a text line. |

Unknown tools and bad arguments are JSON-RPC error `-32602` (invalid params). The input schema is generated from `StatsArgs`, so it cannot drift from the validation.
<!--#endif-->
