# dotnet-cli-template agent guide

This repo is a `dotnet new` template package (`Spectacl3.Templates`) with two templates. Generated projects have their own guide at `templates/cli/AGENTS.md`; this file is about changing the templates themselves.

## Layout

- `templates/cli`: the `s3-cli` NativeAOT CLI template (flags `e2e`, `mcp`, `release`, `oss`, plus `author` and `owner`).
- `templates/script`: the `s3-script` single-file script template.
- `build.cs`: `pack`, `test`, `ci`. This is the test harness.
- `Spectacl3.Templates.csproj`: packs `templates/**` as content. `<Version>` is bumped by release-please, do not edit it by hand.
- `.github/workflows`: this repo's CI, CodeQL, scorecard, dependency review, release. `templates/cli/.github` is generated output and is a different thing.
- `docs/decisions.md`: settled choices with evidence. Read before reopening one.

## Token rules

In `templates/cli` sources, `Starter` is the project name, `Prefix` the class prefix, `starter` the lowercase exe name, `STARTER` the env var prefix. Use them in file names, namespaces and text so generation renames everything. A hardcoded sample name will leak into generated projects.

## Conditionals

Flags are symbols in `templates/cli/.template.config/template.json`. In C# files use `#if (e2e)` ... `#endif`; in `build.cs` the same lines are commented (`//#if (e2e)`) so the lines are inert comments in the template source. The file does not run as-is, since `templates/cli/build.cs` declares `NAMES` in both branches. Scaffold it to run it. In markdown use `<!--#if (e2e)-->` ... `<!--#endif-->`. Whole files and folders are dropped by flag in the `sources.modifiers` block of `template.json` (for example `!release` removes the release-please files and workflows). After touching a conditional or a modifier, think through all four combinations in `build.cs`: defaults, minimal, full, bare.

## The loop

`dotnet build.cs test` is the only proof. It takes several minutes (each combination publishes a native exe), so run it once per batch of changes, not per edit. Do not run two at once: they share `artifacts/`. Run from an agent it prints one line per step and only the output of a failing step, with full logs in `artifacts/logs/`. Pass `--verbose` to stream everything.

## Rules

- Never invent or recall an action SHA. Resolve it with `gh api repos/<owner>/<repo>/git/ref/tags/<tag>`, dereferencing annotated tags through `git/tags/<sha>`. Pin with a `# vX.Y.Z` comment.
- Workflows get top-level `permissions: contents: read`, `concurrency`, and `persist-credentials: false` on checkout. Elevate per job only.
- Never pass `${{ }}` expressions straight into `run:`. Go through `env:`.
- Every change is proven by `dotnet build.cs test`. Docs-only changes excepted.
- Conventional commits, lowercase, one concern per commit.
- Record non-obvious decisions in `docs/decisions.md` with the evidence.
