# Security policy

## Supported versions

Only the latest release of `Spectacl3.Templates` gets fixes. The package is pre-1.0, so expect minor versions to carry them.

## Reporting a vulnerability

Use GitHub private vulnerability reporting: [report a vulnerability](https://github.com/codywilliamson/dotnet-cli-template/security/advisories/new). Please do not open a public issue.

Include the template and flags, the generated file or workflow involved, and steps to reproduce.

I'll acknowledge within 5 days and aim to have a fix or a clear plan within 30. This is a one-person project, so those are targets, not a contract. You'll get credit in the advisory unless you ask otherwise.

## Scope

In scope:

- the template package and its build and release workflows in this repo
- what the templates generate, including the workflows under `templates/cli/.github`. A generated project that ships an unpinned action, excess token permissions or a script-injection pattern counts
- supply chain issues in how the package is built and published

Out of scope:

- bugs in projects you generated, once you've changed them
- vulnerabilities in the .NET SDK, NuGet or GitHub Actions themselves; report those upstream
- findings that need a malicious maintainer or a compromised local machine
