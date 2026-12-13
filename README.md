# dotnet-cli-template

[![ci](https://github.com/codywilliamson/dotnet-cli-template/actions/workflows/ci.yml/badge.svg)](https://github.com/codywilliamson/dotnet-cli-template/actions/workflows/ci.yml)
[![OpenSSF Scorecard](https://api.scorecard.dev/projects/github.com/codywilliamson/dotnet-cli-template/badge)](https://scorecard.dev/viewer/?uri=github.com/codywilliamson/dotnet-cli-template)
[![license](https://img.shields.io/badge/license-MIT-blue)](LICENSE)

`dotnet new` templates for C# command-line tools. One command gives you a NativeAOT CLI repo that is already an open source project: tested output for people, pipes and agents, hardened CI, signed-off releases, issue forms and a security policy.

| template | short name | produces |
|---|---|---|
| Spectacl3 CLI | `s3-cli` | A NativeAOT CLI repo: XenoAtom.CommandLine, pretty/plain/json output, TUnit tests, a `build.cs` loop, CI, release pipeline, community and security files. |
| Spectacl3 Script | `s3-script` | A single-file `dotnet run name.cs` script with usage check, step output, `--json` and exit codes. |

## What the scaffold looks like

```console
$ widget stats .
dir  .

   14.9 KB  docs/spec.md
    4.1 KB  src/Cli/App.cs
     900 B  README.md

✓ 3 files, 19.9 KB in 1ms

$ widget stats . --json
{"dir":".","files":3,"bytes":20400,"largest":[{"path":"docs/spec.md","bytes":15300},{"path":"src/Cli/App.cs","bytes":4200},{"path":"README.md","bytes":900}],"truncated":false}

$ widget doctor --plain
doctor
  cwd          C:\work\demo
ok dotnet (288ms)  10.0.401
ok git (73ms)  git version 2.35.1.windows.2
done: all checks passed (361ms)

$ widget stats nope
widget: directory 'nope' does not exist
  try: widget stats .
```

Pretty output only runs on a terminal. Piped, in CI or under an agent it is plain text with zero escape bytes, and `--json` gives one object per line. Snapshot tests in the scaffold pin all three.

The build loop does the same. Run by an agent, `dotnet build.cs ci` is seven lines, and a failing step prints only its own output:

```console
$ dotnet build.cs ci --agent
Widget ci: 5 steps
ok restore 5.7s
ok build 6.2s
ok publish 33.1s
ok unit 11.4s
ok e2e 4.1s
done: ci passed in 1m00s
```

On GitHub Actions it folds each step into a group, annotates the failing step and writes a step summary table.

## Install

Needs the .NET 10 SDK.

From a clone:

```sh
dotnet new install ./templates/cli --force
dotnet new install ./templates/script --force
```

Once the first release is on nuget.org, `dotnet new install Spectacl3.Templates` does the same.

## s3-cli

```sh
dotnet new s3-cli -n Acme.Tools                       # everything on, no mcp
dotnet new s3-cli -n Widget --mcp true                # add a stdio MCP server
dotnet new s3-cli -n Widget --owner acme --author "Acme Inc"
dotnet new s3-cli -n Widget --oss false --e2e false --release false
```

The name becomes the namespace, project and folder names. The exe and command name is the last segment, lowercased (`Acme.Tools` gives `tools`).

| flag | default | adds |
|---|---|---|
| `--e2e` | `true` | `tests/<Name>.E2E`, which drives the published native exe |
| `--mcp` | `false` | `<name> mcp`, a stdio MCP server on `ModelContextProtocol.Core` |
| `--release` | `true` | release-please, plus a publish workflow that builds win-x64, linux-x64 and osx-arm64 archives with SHA256 files and build provenance attestations, plus `install.ps1` and `install.sh` one-line installers and a `<name> update` command that read those archives |
| `--oss` | `true` | LICENSE, SECURITY, CONTRIBUTING, code of conduct, issue forms, PR template, CODEOWNERS, labels, dependabot, CodeQL, dependency review, OpenSSF Scorecard and `eng/github-setup.cs` |
| `--author` | `Cody Williamson` | copyright holder and package author |
| `--owner` | `codywilliamson` | GitHub owner used in links and CODEOWNERS |

Always included: `stats <dir>` and `doctor` example commands, a README, TUnit unit and snapshot tests, `build.cs` (`restore build test publish ci`), CI on windows, ubuntu and macos, `AGENTS.md`, an embedded agent skill for using the tool (`<name> skill`), a `.claude/skills/dotnet-cli` skill for agents changing it (adding commands, errors and exit codes, safety, packages), `docs/decisions.md` and `docs/specs/cli.md`. Creating the project restores it, which writes the lock files. Commit them.

Inside the new project:

```sh
dotnet build.cs ci                          # restore, build, publish native, unit, e2e
artifacts/publish/widget stats .
dotnet run eng/github-setup.cs -- --dry-run # then without --dry-run once the repo is on GitHub
```

`eng/github-setup.cs` syncs the labels and turns on private vulnerability reporting, secret scanning with push protection, dependabot, the Actions permission release-please needs to open its PR, and a ruleset on main that requires the `ci` check. It is safe to run again.

Every workflow in the scaffold pins its actions to a commit SHA, starts from `permissions: contents: read` and passes [zizmor](https://github.com/zizmorcore/zizmor) and actionlint with no findings. This repo's CI lints them on every push.

NativeAOT on Windows needs the VS C++ build tools. `build.cs` adds `vswhere.exe` to PATH for its child processes.

## s3-script

```sh
dotnet new s3-script -n deploy      # writes deploy.cs
dotnet run deploy.cs -- .
dotnet publish deploy.cs            # NativeAOT exe
```

## Develop the templates

```sh
dotnet build.cs test
```

Packs the templates, installs them into an isolated hive under `artifacts/`, generates four `s3-cli` combinations plus a script, runs `dotnet build.cs ci` inside each generated project, checks the agent-mode output of the generated build script, then runs and publishes the script. It takes about five minutes because each combination publishes a native exe.

Template tokens in the cli sources: `Starter` is the project name, `Prefix` the class prefix (last name segment), `starter` the lowercase exe name and `STARTER` the env var prefix.

Agents start at [AGENTS.md](AGENTS.md). Contributions go through [CONTRIBUTING.md](CONTRIBUTING.md), vulnerabilities through [SECURITY.md](SECURITY.md), and settled choices live in [docs/decisions.md](docs/decisions.md). MIT licensed.
