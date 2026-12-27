# Build

How the solution is built, versioned, checked, and released, and the conventions for the shell scripts. The commands
are in [Commands](commands.md).

## Build configuration

- `Directory.Build.props`: settings for every project: `net10.0`, nullable, implicit usings, `TreatWarningsAsErrors`,
  analyzers with code style enforced in the build, NuGet audit, lock files, SourceLink, symbol packages, and
  versioning. Projects are not packable unless they say so; the five packages under `src/` do.
  - A project whose name ends in `Tests` is a test project. It gets xUnit v3 on Microsoft.Testing.Platform
    (`xunit.v3.mtp-v2`), `coverlet.MTP`, and the xUnit analyzers automatically.
  - Every project gets the Escendit analyzer packages and `Escendit.Tools.Branding`, which sets the authors, licence,
    icon, and package README.
- `Directory.Packages.props`: central package management, exact versions only. See [Dependencies](dependencies.md).
- `.globalconfig`: analyzer severities. Every CA2xxx, CA3xxx, and CA5xxx rule is an error, except CA2007
  (`ConfigureAwait`), which is off because Cairn's code runs on the Orleans scheduler (see [Orleans](orleans.md)).
- `.editorconfig`: formatting and code style.
- `nuget.config`: nuget.org only, with package source mapping.
- Public API: each package tracks its API in `PublicAPI.Shipped.txt` and `PublicAPI.Unshipped.txt`
  (`Microsoft.CodeAnalysis.PublicApiAnalyzers`). A new or changed public API adds its lines to
  `PublicAPI.Unshipped.txt` in the same change. The build fails otherwise.
- The source generator and analyzer, `src/Orleans/Escendit.Orleans.EventSourcing.Cairn.Generators`, target
  `netstandard2.0` and aren't a package: `Escendit.Orleans.EventSourcing.Cairn` packs the assembly under
  `analyzers/dotnet/cs`, with no package dependency. A project in this repository that declares a grain references it
  as an analyzer (`OutputItemType="Analyzer" ReferenceOutputAssembly="false"`), as the package would bring it. Its
  diagnostics are listed in its `AnalyzerReleases.Unshipped.md`.
- `Solution.slnx` lists every project. A new project is added there.

## Versioning

The five packages share one version: the Orleans version they're built against.

- The version is `$(OrleansVersion)`, or `$(OrleansVersion).$(PackageRevision)` for a re-release of our own fixes
  against the same Orleans version (`10.4.2`, `10.4.2.1`).
- `OrleansVersion` stays in the **first** `PropertyGroup` of `Directory.Packages.props`, and the Orleans version
  isn't repeated anywhere else in that file. Renovate reads properties only from there, and bumps the version by
  replacing the old string.
- To re-release, set `PackageRevision` and `PackageRevisionOrleansVersion` (the current `OrleansVersion`) in
  `Directory.Build.props`, never in `Directory.Packages.props`. The revision applies only while the two match, so the
  next Orleans bump drops it by itself. The build fails when a revision has no `PackageRevisionOrleansVersion`.
- A prerelease appends `-$(VersionSuffix)` (`10.4.2-rc.1`). `VersionSuffix` is never committed: the release workflow
  takes it from the tag. Only `rc.N` is released.
- `scripts/tests/package-version.test.sh` checks all of this, and `PackageVersionTests` checks it in the built
  assemblies.
- `renovate.json` moves every `Microsoft.Orleans.*` package and `OrleansVersion` in one `orleans` PR. Orleans majors
  and prereleases are never auto-merged.

## CI

CI follows `escendit/orleans-streaming-nats`. The workflows run on every pull request and push to `main`, and the
required ones in the merge queue too. Which of them block a merge is in
[Security → Gate status](security.md#gate-status).

| Workflow | Jobs |
| --- | --- |
| `ci.yml` | The Orleans version guard, the version, release-check, and `AGENTS.md` size script tests, `scripts/check-agents-md-size.sh`, a locked restore, a Release build, unit then integration tests, pack, and a Betterleaks scan of the full history. The `Lint` job runs the deny-list check and its tests (see [Security → Deployment details](security.md#deployment-details)). |
| `codeql.yml` | CodeQL for C#, failing on high or critical alerts. |
| `dependency-review.yml` | `scripts/sync-keystone.sh --check` and its tests, a dependency snapshot, and a review against the licence allow-list, read from `.keystone/`. |
| `conventional-commits.yml` | The PR title and every commit, with `scripts/check-commit-message.sh --strict`. |
| `agent-skills.yml` | `scripts/sync-agent-skills.sh --check`, `scripts/check-skill-overlays.sh`, and their tests, when a vendored or build file changed. |
| `sonar.yml` | Secretless SonarQube Cloud analysis with coverage. Not in the merge queue, and skipped for pull requests from forks. |
| `release-drafter.yml`, `release.yml` | See [Releasing](#releasing). |

Rules for every workflow are in [Security → Workflows](security.md#workflows).

## Releasing

Every release is published by a human from a draft. Nothing publishes on a push.

1. Release Drafter keeps a stable draft (`v10.4.2`) and a prerelease draft (`v10.4.2-rc.1`), with the merged PRs
   sorted by their Conventional Commit type. Before the first published release, they list every change since the
   root commit (`scripts/release-check.sh baseline`).
2. A maintainer reviews a draft and publishes it, keeping its pre-release flag.
3. `release.yml` checks the tag against the version (`scripts/release-check.sh`), builds, tests, packs the five
   packages, creates a CycloneDX SBOM and the build provenance and SBOM attestations, attaches them to the release,
   and publishes to nuget.org through trusted publishing. No NuGet API key is stored anywhere.
4. After a stable release, a `build(api)` PR moves each package's `PublicAPI.Unshipped.txt` entries to
   `PublicAPI.Shipped.txt`.

An agent never publishes a release, pushes a tag, or pushes a package.

## Shell scripts

Scripts in `scripts/` and their tests in `scripts/tests/` are Bash with `set -euo pipefail`, and say what they need
in their header comment. SonarQube Cloud checks them with its built-in shell rules, which can't be configured per
repository, so follow them instead of excluding them:

- **Function names are snake_case** (`shell:S100`). Test functions are
  `given_<context>_when_<action>_then_<expected_result>`.
- **Copy positional parameters into named locals** before using them (`shell:S7679`): `local expected="$1"`.
- **Name a literal that repeats** as a constant (`shell:S1192`): `readonly AGENTS_MD="AGENTS.md"`.
- **Every `case` has a default `*)` branch** (`shell:S131`) that fails loudly.
- A script has a test in `scripts/tests/<script>.test.sh` that never changes the working tree: it works in a
  `mktemp -d` root removed on exit.
- Exit status: 0 success, 1 a failed check, 2 a usage error.
- Don't add a SonarQube Cloud exclusion or turn a rule off. If a rule really doesn't fit, raise it in an issue.
- A script ported from another Escendit repository names its source and commit in the header comment.
