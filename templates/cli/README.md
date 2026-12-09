# Starter

A small native command-line tool with output made for humans, pipes and agents.

```console
$ starter stats .
dir  .

   14.9 KB  docs/spec.md
    4.1 KB  src/Cli/App.cs
     900 B  README.md

✓ 3 files, 19.9 KB in 1ms

$ starter stats . --json
{"dir":".","files":3,"bytes":20400,"largest":[{"path":"docs/spec.md","bytes":15300},{"path":"src/Cli/App.cs","bytes":4200},{"path":"README.md","bytes":900}],"truncated":false}

$ starter stats nope
starter: directory 'nope' does not exist
  try: starter stats .
```

## Install

<!--#if (release)-->
Download the archive for your platform from the [latest release](https://github.com/codywilliamson/starter/releases/latest), unpack it and put `starter` on your PATH.

| platform | archive |
|---|---|
| Windows x64 | `starter-<version>-win-x64.zip` |
| Linux x64 | `starter-<version>-linux-x64.tar.gz` |
| macOS arm64 | `starter-<version>-osx-arm64.tar.gz` |

<!--#if (oss)-->
Each archive has a `.sha256` file and a build provenance attestation. To check one:

```sh
gh attestation verify starter-<version>-linux-x64.tar.gz --repo codywilliamson/starter
```

See [SECURITY.md](SECURITY.md) for details.

<!--#endif-->
Or build it yourself, below.
<!--#else-->
Build from source, below.
<!--#endif-->

## Quickstart

```sh
starter stats .        # file count, total size and the largest files
starter doctor         # checks that dotnet and git are installed
starter --help         # usage, flags and examples on one screen
```

## Output modes

The same command prints differently depending on who is reading.

| mode | when | what you get |
|---|---|---|
| pretty | a terminal | color, a spinner per step, clickable paths |
| plain | `--plain`, `CI` set, or stdout is piped | no escape codes, stable line prefixes |
| json | `--json` | one JSON object, snake_case keys, relative paths |

Results go to stdout. Progress, warnings and errors go to stderr. Exit codes are `0` success, `1` a command ran and failed, `2` usage error, `3` cancelled.

## Use it from an agent

Agent mode (`--agent`, or one of the `CLAUDECODE`, `CODEX_SANDBOX` and `CODEX_SANDBOX_NETWORK_DISABLED` env vars) prints plain output, never prompts, and adds one summary line on stderr. Ask for `--json` when you want to parse the result:

```sh
starter stats src --json
```

`starter skill` prints the agent skill for this tool. Save it where your agent reads skills:

```sh
mkdir -p ~/.claude/skills/starter
starter skill > ~/.claude/skills/starter/SKILL.md
```
<!--#if (mcp)-->

`starter mcp` runs a stdio MCP server with a `stats` tool, for agents that call this repeatedly in a session.
<!--#endif-->

## Build and test

You need the .NET 10 SDK. On Windows, NativeAOT linking also needs the Visual Studio C++ build tools.

```sh
dotnet build.cs ci     # restore, build, publish the native exe, run the tests against it
```

Single steps are `restore`, `build`, `test` and `publish`. See [AGENTS.md](AGENTS.md) for the layout and rules, and [docs/specs/cli.md](docs/specs/cli.md) for the full command and output spec.
<!--#if (oss)-->

## Contributing and security

Read [CONTRIBUTING.md](CONTRIBUTING.md) before opening a pull request. Report vulnerabilities privately, see [SECURITY.md](SECURITY.md). Licensed under the [MIT license](LICENSE).
<!--#endif-->
