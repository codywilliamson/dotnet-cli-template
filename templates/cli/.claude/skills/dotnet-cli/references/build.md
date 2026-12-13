# Build and packages

## build.cs

`dotnet build.cs <target> [--rid <rid>]` is a file-based app at the repo root and the only way to run steps. Targets are listed in `Targets.NAMES`. `ci` is restore (`--locked-mode`), build `--no-restore`, publish, unit tests `--no-build`<!--#if (e2e)-->, then e2e `--no-build` against the published exe via `STARTER_EXE`<!--#endif-->. It stops at the first failure and exits with that step's own code. A usage error exits 2.

To add a step, add a `Step` factory beside `Restore`/`Build`/`Publish`, add the target name to `NAMES`, and add it to `For` (and to `Ci` if it gates merges). Repo root comes from `AppContext.GetData("EntryPointFileDirectoryPath")`, never the cwd.

## Properties that decide what breaks

- `Directory.Build.props`: `TreatWarningsAsErrors`, `EnforceCodeStyleInBuild`, `TrimmerSingleWarn=false` (report every IL warning), `InvariantGlobalization`, central package versions, lock files. `src/Directory.Build.props` adds `IsAotCompatible` so libraries run the AOT analyzers.
- `.editorconfig` rules are build errors: file-scoped namespaces, braces always, `const` names UPPER_SNAKE (IDE1006), `.ps1` stays CRLF. If the build fails on a style rule, fix the code, do not loosen the rule.
- `src/Starter/Starter.csproj` has `PublishAot` and no lock file (reason in [AGENTS.md](../../../../AGENTS.md#rules-that-came-from-spikes)). `skills/starter/SKILL.md` is embedded as `SKILL.md`. Embed any other helper script or template the same way instead of shipping loose files.
- `global.json` pins the SDK and sets the test runner to Microsoft.Testing.Platform, which TUnit needs. After an SDK bump, run `dotnet build.cs restore` to refresh the lock files, because the ILLink version moves.
- NuGet advisories are warnings locally and errors in CI ([docs/decisions.md](../../../../docs/decisions.md)). Do not suppress NU1903 to get CI green.

## Publishing

`dotnet publish src/Starter -c Release -o artifacts/publish [-r <rid>]`. NativeAOT does not cross-compile across OSes, so each OS publishes on its own runner.
<!--#if (release)-->
Versions are bumped by release-please from conventional commits, so never edit `<Version>` by hand. `publish.yml` builds the archives the installers and `update` read, see [AGENTS.md](../../../../AGENTS.md#layout).
<!--#endif-->
