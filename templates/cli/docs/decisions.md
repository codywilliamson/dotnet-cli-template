# Decisions

Newest first. Each entry says what was decided, why, and the evidence. Superseded entries stay, marked as such.
<!--#if (oss)-->

## 2026-12-09: community files, hardened workflows and a repo setup script

A scaffold ships LICENSE, SECURITY.md, CONTRIBUTING.md, CODE_OF_CONDUCT.md, issue forms, a PR template, CODEOWNERS, dependabot and a label set when `--oss` is on (the default). `--oss false` leaves only the README on top of the lean scaffold. The author and GitHub owner are template parameters so other people can scaffold without editing files.

Workflows follow the rules the OpenSSF Scorecard checks: read-only top-level permissions with job-level elevation, every action pinned to a full commit SHA, `persist-credentials: false`, and no expression interpolated into `run:` scripts. With the release workflows, archives get a `.sha256` file and a build provenance attestation from `actions/attest-build-provenance`, so users can run `gh attestation verify`. The `ci` workflow ends in a gate job named `ci`, so the branch ruleset requires one stable check name instead of a three-entry OS matrix.

`eng/github-setup.cs` configures the repo through `gh` because those settings live outside git and are easy to forget. It is a file-based app with no packages, supports `--dry-run`, and reports `ok`, `changed` or `failed` per step.

Evidence: this template repo's CI lints the template workflow sources with `actionlint` and `zizmor` on every push, three generated variants were linted by hand on 2026-12-09, and `eng/github-setup.cs --dry-run` runs against a scaffold without touching GitHub.
<!--#endif-->

## 2026-11-24: NuGet advisories are warnings locally, errors in CI

The SDK ships `Microsoft.DotNet.ILCompiler`, so an advisory on it (GHSA-p3jp-9v83-76w9 on 10.0.12, SDK 10.0.401) can't be fixed by bumping a package, only by updating the SDK. With `TreatWarningsAsErrors` it broke the template's post-create restore on any machine with that SDK. `Directory.Build.props` now keeps NU1901-NU1904 as warnings unless `CI=true`, so a scaffold restores and the advisory still shows, while CI (where setup-dotnet installs the latest patch) still fails on one.

Evidence: `dotnet new s3-cli` on SDK 10.0.401 restored with a NU1903 warning and `dotnet build.cs ci` passed; `CI=true dotnet restore` still failed with NU1903.

## 2026-10-05: NativeAOT with the XenoAtom stack

The tool publishes as one NativeAOT binary and uses `XenoAtom.CommandLine` for parsing and `XenoAtom.Terminal` (+ `.UI` for the spinner and prompts) for output. All of them publish with zero IL2xxx/IL3xxx warnings, which matters because warnings are errors here. JSON is source-generated, and there is no hosting, DI container or logging framework, which keeps startup fast and the binary small.

Evidence: `dotnet build.cs ci` passes on the template's own CI, publishing the native exe and running the <!--#if (e2e)-->e2e suite<!--#else-->tests<!--#endif--> against it.
