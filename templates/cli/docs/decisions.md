# Decisions

Newest first. Each entry says what was decided, why, and the evidence. Superseded entries stay, marked as such.
<!--#if (release)-->

## 2026-12-12: install is a pair of one-line scripts, not winget or scoop

A fresh machine had no way in except downloading an archive by hand. `install.ps1` and `install.sh` at the repo root do it in one line (`irm .../install.ps1 | iex`, `curl -fsSL .../install.sh | sh`) and leave upgrades to `starter update`. Package managers need a manifest repo or a review queue per release and lag behind the tag. The scripts read the same release assets `publish.yml` already uploads (`starter-<version>-<rid>.zip` or `.tar.gz` with one top folder, plus a `.sha256` next to it), so they ship the moment a release does. If the archive name, layout or checksum file changes in `publish.yml`, both scripts change in the same commit.

- **User scope only.** Windows installs to `%LOCALAPPDATA%\Programs\starter` and appends that folder to the user Path in the registry (only when missing, without expanding other entries). Linux and macOS install to `~/.local/share/starter` with a symlink in `~/.local/bin`; shell rc files are never edited, the script prints the `export PATH` line instead. No admin, no sudo.
- **Checksum is verified and fail-closed.** The `.sha256` comes from the same release as the archive, so it catches a bad or truncated download, not a compromised release<!--#if (oss)-->; `gh attestation verify` covers that<!--#endif-->. The archive is unpacked in a temp folder and only moved into place after the hash and the presence of the exe check out.
- **An existing install is not touched** unless `STARTER_FORCE` is set; the message points at `starter update`. `STARTER_NO_PATH` exists so tests don't edit a real PATH.
- **The zip is extracted with `System.IO.Compression.ZipFile`**, not `Expand-Archive`: modules such as Pscx shadow `Expand-Archive` with a different signature.
- **Replacing files is a rename, not an overwrite.** Each existing file becomes `<name>.old`, the new one moves in, and any failure renames everything back. On Windows a running exe can be renamed but not overwritten.
- **Symlink and `update`.** .NET resolves `Environment.ProcessPath` to the real file on Linux and macOS, so `update` through the `~/.local/bin` symlink acts on `~/.local/share/starter`.
- **Only win-x64, linux-x64 and osx-arm64.** Windows on ARM gets the x64 build under emulation. Anything else stops with a link to the releases page.

## 2026-12-12: `starter update` only talks to the network when asked

`starter update` replaces the installed exe with the latest release. It is the only code that opens a connection to anything but loopback, so the rules are narrow: it runs only on an explicit `starter update` (or `update --check`), never at startup and never inside another command, and there is no background or periodic version check. A tool should not phone home on its own.

- **What it sends.** One `GET https://api.github.com/repos/<owner>/starter/releases/latest`, then (unless `--check` or already current) a `GET` of the archive and of its `.sha256` from the `browser_download_url` the release lists. No token, no cookies, no machine id, no paths. GitHub sees the IP and the starter version like any download.
- **Hosts are allowlisted.** Only https to `api.github.com`, `github.com`, `objects.githubusercontent.com` and `release-assets.githubusercontent.com`. Redirects are followed by hand with a hop limit and every hop is checked against the same rule. The test seam swaps the rule for plain http to loopback and nothing else, so tests can run a fake release server without TLS.
- **Fail closed.** A missing, malformed or mismatched `.sha256` installs nothing, and so does a timeout or a download over its byte cap. Archive entries are checked one by one: plain files and folders only, only inside the stage folder, no links. The `.sha256` comes from the same release as the archive, so it catches a bad download, not a compromised release<!--#if (oss)-->; `gh attestation verify` covers that and `update` does not run it<!--#endif-->.
- **The swap is renames.** Same order and rollback as the install scripts. Leftover `<name>.old` and `<name>.old.<n>` files are swept at the start of every run, but only for the names starter ships, so a shared bin directory's other files are safe. Stale `.starter-update-*` stage folders in the install dir are removed at the same time. The GitHub repo name must equal the exe name, because both come from the same template token.
- **`--check` exits 0** whether or not an update exists. The exit codes have no "found something" code, so a script reads the status in the output instead.

Evidence: the unit and e2e tests for `update` run a fake release server on loopback and cover version compare, asset names per runtime id, the url rule, hash verify (pass, mismatch, empty, malformed), swap with rollback, a bad checksum and the agent-mode exit 2. The same rules shipped in muster, where `update` moved a real win-x64 install between two live releases and the install scripts ran against a live release.
<!--#endif-->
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
