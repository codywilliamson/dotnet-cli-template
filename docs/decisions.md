# Decisions

Settled choices for this repo, with the evidence. Reopen one only with new evidence.

## Installer and updater ride on the release flag

`install.ps1`, `install.sh` and `<name> update` all download the archives and `.sha256` files that `publish.yml` uploads, so without the release flag they have nothing to read. They ship with `--release` (default on) and drop with `--release false`. A separate flag would add an invalid combination (update on, release off) and a fifth combination to `build.cs test`, for no scaffold that wants one without the other. The `!release` modifier in `template.json` lists the scripts and the update sources, tests and fakes.

Evidence: ported from muster, where they shipped as v1.6.x and were run against live releases on win-x64 (install into a scratch dir, `--version`, second run refused with the `update` hint).

## Pin every action to a full commit SHA

Tags are mutable; a compromised or force-moved tag runs attacker code with the job's token. Every `uses:` is a 40-char SHA with a `# vX.Y.Z` comment, and dependabot's github-actions ecosystem updates both together. zizmor's `unpinned-uses` audit enforces it: it reported 7 errors on the unpinned template workflows and 0 on the pinned ones in this repo.

SHAs come from `gh api repos/<owner>/<repo>/git/ref/tags/<tag>`. When the ref is an annotated tag (`object.type == "tag"`, as with `github/codeql-action`), dereference it with `git/tags/<sha>` to get the commit. The table of what was resolved is in the PR that introduced the workflows.

## Least-privilege tokens

Each workflow sets `permissions: contents: read` at the top. Jobs that need more (`security-events: write` for CodeQL and scorecard, `contents`/`pull-requests: write` for release-please, `id-token` and `attestations: write` for publish) declare it on the job. Checkouts use `persist-credentials: false` so later steps cannot reuse the token from `.git/config`. zizmor's `excessive-permissions` audit caught the old template release workflow granting write at the top level.

## NuGet trusted publishing, no API key

`NuGet/login` exchanges the job's GitHub OIDC token for a short-lived API key, so there is no long-lived secret to leak or rotate. The publish job runs in the `nuget` environment, and the trusted publisher policy on nuget.org is bound to this repo, the `release-please.yml` workflow and that environment. The NuGet username is not secret and lives in the repo variable `NUGET_USER`. While that variable is unset the login and push steps skip, so a release still ships as a GitHub release with the attested nupkg attached, and NuGet publishing turns on when the variable is set.

## Provenance on the package

`actions/attest-build-provenance` attests the nupkg before it is pushed, so a consumer can run `gh attestation verify <file>.nupkg --repo codywilliamson/dotnet-cli-template`. The same file is attached to the GitHub release.

## release-please with the simple type

The project is a content package, not a library with a changelog per package, so `release-type: simple` fits. Version lives in `Spectacl3.Templates.csproj` and is bumped through the xml extra-file updater on `//Project/PropertyGroup/Version`. The manifest starts at 0.1.0 to match the csproj. `bump-minor-pre-major` keeps breaking changes at minor bumps until 1.0.

Release PRs created with the default `GITHUB_TOKEN` do not trigger other workflows, so CI will not run on them. The ruleset on `main` requires `ci`, so the owner merges the release PR with the admin bypass, or gives release-please a fine-grained token or a GitHub App token so `ci` runs. The job also has `issues: write` because the action labels PRs through the issues API (its README lists it).

## CodeQL uses build-mode none

The root project has no compiled code and the template sources are not buildable until generated (they contain tokens and conditionals). `build-mode: none` analyzes the `.cs` files as text-extracted source without needing a build, and the `actions` language covers the workflows themselves.

## Lint the workflows, including generated ones

CI runs actionlint and zizmor over `.github/workflows` and `templates/cli/.github/workflows`, because the templates ship those workflows into every generated project. A finding in the template is a finding in everyone's repo.

## NoDefaultExcludes in the package

`dotnet pack` drops files that start with a dot unless told otherwise. Before the change it warned NU5119 for `templates/cli/.editorconfig`, `.gitattributes` and `.gitignore`, so generated projects were missing them (83 files in the nupkg). With `<NoDefaultExcludes>true</NoDefaultExcludes>` all three ship (86 files) and `bin/` and `obj/` stay out through the explicit Exclude.
