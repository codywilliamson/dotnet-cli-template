# Contributing

Small, focused changes are easiest to review. Open an issue first for anything bigger than a bug fix.

## Set up

You need the .NET 10 SDK (see `global.json`). On Windows, NativeAOT linking also needs the Visual Studio C++ build tools.

```sh
git clone https://github.com/codywilliamson/starter
cd starter
dotnet build.cs ci
```

`dotnet build.cs ci` restores, builds, publishes the native exe and runs the tests against it. A change is ready when it passes. Individual steps are `restore`, `build`, `test` and `publish`.

## Making a change

- Branch from `main` and keep one concern per pull request.
- Add or update a test for the behavior you changed. Output is a contract: if you change a flag, a JSON shape or an exit code, update `skills/starter/SKILL.md` and `docs/specs/cli.md` in the same change.
- Commit messages use conventional commits, lowercase: `fix: handle empty dir`, `feat(stats): add --depth`.<!--#if (release)--> Release notes come from them.<!--#endif-->
- Mention the issue (`fixes #12`) in the commit or the pull request.
- New dependencies must publish under NativeAOT with zero IL2xxx/IL3xxx warnings.

## Workflows and security

Keep workflow permissions read-only at the top and elevate per job. Pin every action to a full commit SHA with a version comment. Never put `${{ }}` expressions straight into a `run:` script, pass them through `env:`.

<!--#if (release)-->
## Releases

release-please opens a release pull request from the commit messages. Pull requests opened with the default `GITHUB_TOKEN` do not trigger `ci`, and the `main` ruleset requires it, so the owner merges the release PR with the admin bypass. To have `ci` run on it instead, give the release-please step a personal access token or a GitHub App token.

<!--#endif-->
## Using an agent

Agents are welcome. Read [AGENTS.md](AGENTS.md) first. Issues labeled `agent-ready` have a repro and an acceptance check.

By contributing you agree your work is released under the [MIT license](LICENSE) and that you follow the [code of conduct](CODE_OF_CONDUCT.md).
