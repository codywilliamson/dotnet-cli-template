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
Install the latest release for your user, no admin or root:

```powershell
irm https://raw.githubusercontent.com/codywilliamson/starter/main/install.ps1 | iex
```

```sh
curl -fsSL https://raw.githubusercontent.com/codywilliamson/starter/main/install.sh | sh
```

Both look up the latest release, download the archive and its `.sha256`, refuse to install if the hash doesn't match, and print `starter --version`. The hash comes from the same release as the archive, so it catches a corrupted or truncated download, not a compromised release<!--#if (oss)-->; for that, verify the archive's attestation (below)<!--#endif-->. Windows on ARM gets the x64 build, which runs under emulation. Read the scripts first if you like: [install.ps1](install.ps1), [install.sh](install.sh).

On Windows, `install.ps1` goes to `%LOCALAPPDATA%\Programs\starter` and adds that folder to your user PATH. It is safe to run again: the same version is a no-op that still makes sure PATH is set, and a different version (older or newer) is installed over the current one, even while `starter` is running. It prints a title, one line per step (`resolve`, `download`, `verify`, `install`, `path`, `check`) and the commands to try next. Output is plain on CI, when redirected or without VT support, and agent mode (`CLAUDECODE`, `CODEX_SANDBOX`) adds a one-line summary on stderr. It works in Windows PowerShell 5.1 and PowerShell 7, and it never closes your shell: a failure prints the reason and sets `$LASTEXITCODE` (exit 1, or 2 for bad arguments when run as a file).

Options, as parameters or environment variables (a parameter wins), when you run it as a scriptblock or a file:

```powershell
& ([scriptblock]::Create((irm https://raw.githubusercontent.com/codywilliamson/starter/main/install.ps1))) -Version 1.2.3 -Force
.\install.ps1 -Uninstall
```

| parameter | variable | meaning |
|---|---|---|
| `-Version 1.2.3` | `STARTER_VERSION` | Pin a release instead of the latest. |
| `-InstallDir <dir>` | `STARTER_INSTALL_DIR` | Install somewhere else. |
| `-Force` | `STARTER_FORCE=1` | Reinstall even when that version is already there. |
| `-NoPath` | `STARTER_NO_PATH=1` | Leave your PATH alone. |
| `-Uninstall` | | Remove the files, the folder if it is empty, and the PATH entry (unless `-NoPath`, or the folder still holds other files). Running it again is fine. |

Set `GITHUB_TOKEN` to raise GitHub's 60 requests an hour limit. It is sent to `api.github.com` only, never to a download host, and only from PowerShell 7+: Windows PowerShell 5.1 would forward it on a redirect to another host, so it never sends it.

`install.sh` is simpler. On Linux and macOS it goes to `~/.local/share/starter` with a symlink at `~/.local/bin/starter`, and you get a hint if that folder isn't on your PATH (your shell rc files are never edited). `STARTER_INSTALL_DIR` and `STARTER_VERSION` work the same. If starter is already there it stops and points you to `starter update`; `STARTER_FORCE=1` reinstalls over it. It has no uninstall: delete `~/.local/share/starter` and the symlink.

Upgrade later with `starter update` (`starter update --check` only looks).

To install by hand, download the archive for your platform from the [latest release](https://github.com/codywilliamson/starter/releases/latest), unpack it and put `starter` on your PATH.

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
