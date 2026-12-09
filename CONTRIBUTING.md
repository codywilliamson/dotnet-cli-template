# Contributing

Issues and pull requests are welcome. Small, scoped changes land fastest.

## The loop

```sh
dotnet build.cs test
```

This packs the templates, installs them into an isolated hive under `artifacts/`, generates three `s3-cli` combinations and one script, and runs `dotnet build.cs ci` inside each. It takes several minutes because each combination publishes a native exe. You need the .NET 10 SDK, and on Windows the VS C++ build tools.

A change is done when that command passes. Paste the tail of its output in the pull request.

## Template tokens

Sources under `templates/cli` use these placeholders, which `dotnet new` replaces:

- `Starter` is the project name
- `Prefix` is the class prefix (last name segment)
- `starter` is the lowercase exe name
- `STARTER` is the env var prefix

Optional files and sections use template conditionals (`#if (e2e)`, `<!--#if (mcp)-->`). Check the flag combinations in `build.cs` still generate and build.

## Workflows

Every GitHub Action is pinned to a full commit SHA with a `# vX.Y.Z` comment. Resolve SHAs with `gh api`, never from memory. CI runs actionlint and zizmor, and you can run them locally:

```sh
uvx --from actionlint-py actionlint
uvx zizmor .github/workflows templates/cli/.github/workflows
```

## Commits

Conventional commits, lowercase, short: `feat: add --foo flag`, `fix(script): ...`. One concern per commit. Release notes and version bumps come from these through release-please, so the type matters.
