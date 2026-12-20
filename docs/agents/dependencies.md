# Dependencies

How packages, actions, images, tools, and vendored files are added, pinned, and updated. Every dependency is
something we ship or run, so each one needs a reason, an exact version, and an allowed licence.

## Packages and lock files

- Add or update a version **only** in `Directory.Packages.props` (central package management). Never put `Version`
  or `VersionOverride` on a `PackageReference`.
- **Exact versions only:** no floating versions (`1.*`) and no ranges. Transitive pinning is on, so a
  `PackageVersion` entry also pins a transitive package; say why in a comment next to it.
- Every `Microsoft.Orleans.*` entry uses `$(OrleansVersion)` (see [Build → Versioning](build.md#versioning)). No
  alpha, preview, or experimental Orleans packages (see [Orleans](orleans.md)).
- After a change, run `dotnet restore` (without `--locked-mode`) and commit every changed `packages.lock.json`. CI
  restores in locked mode and fails on a stale lock file. Never edit a lock file by hand.
- NuGet audit fails the build on a known vulnerability of moderate severity or higher, in direct and transitive
  packages. Fix it by updating the package. Don't lower `NuGetAuditLevel`, and don't suppress the advisory.
- `nuget.config` maps every package to nuget.org. Don't add a source.
- Don't add a package without a reason in the PR: what it does that the BCL, Orleans, Npgsql, or FluentMigrator
  doesn't, and why it's well maintained. A package used only by tests or benchmarks goes only in those projects.

## Licences

The licence allow-list is shared by every Escendit repository. It's defined in `escendit/keystone` and vendored, at a
pinned commit, to `.keystone/licenses/allow-list.txt`. Read it there, or print it:

```sh
bash .keystone/scripts/check-license-list.sh --list
```

- The allow-list applies to **code**: the packages, the tests, the benchmarks, and every package they reference or
  ship.
- **Tools** we run unaltered in CI or the build, and that aren't referenced by or shipped with the packages (GitHub
  Actions, the .NET tools in `.config/dotnet-tools.json`, container images that CI runs), are exempt, and may use
  another open-source licence. Each exemption is listed with a comment where it's configured. Never widen the
  allow-list for a tool.
- Don't copy the list into this repository. To change it, change `escendit/keystone` first, then bump the pin (see
  [Keystone](#keystone)).

## Actions, images, and tools

- **Actions** are pinned to a full commit SHA, with the version in a comment. Update both together.
- **Container images** are pinned to a tag and a digest: `postgres:18.7-alpine@sha256:<digest>`, as in
  `PostgreSqlContainerFixture`. Pin the digest of the multi-platform image index, not one platform's image.
- **Downloaded tools** are pinned to a version and a SHA-256 checksum, checked before they run.
- **.NET tools** go in the local tool manifest `.config/dotnet-tools.json`, with an exact version and
  `rollForward: false`, and are installed with `dotnet tool restore`.
- Never download and run an unpinned binary or script, and never pipe a download into a shell.

## Keystone

`keystone.lock.json` lists the files this repository takes from `escendit/keystone`, pinned to a commit.
`scripts/sync-keystone.sh` copies them to `.keystone/`, and `--check` fails when they drift.

- Never edit files in `.keystone/`. Change them in keystone, then bump `sha` in `keystone.lock.json`, run
  `scripts/sync-keystone.sh`, and commit the result.
- The vendored scripts are copied without the executable bit: run them with `bash`.

## Vendored agent skills

Agent skills, agents, and plugins from other repositories are vendored into `.agents/` as plain files.
`.agents/vendor.lock.json` is the source of truth: each entry's repository, tag or branch, commit SHA, path, and
licence. `.claude/skills` is a symlink to `../.agents/skills`.

| Entry | Kind | What it brings |
| --- | --- | --- |
| `orleans` | skill | `.agents/skills/orleans/`, the Orleans skill and its references (managedcode/dotnet-skills). |
| `dotnet-test` | plugin | `.agents/plugins/dotnet-test/` (dotnet/skills), with generated copies of its skills in `.agents/skills/` (including `find-untested-sources`, `run-tests`, and `scaffold-dotnet-test-project`) and of its agents in `.claude/agents/` (`test-engineer`, `code-testing-*`, `test-quality-auditor`, `testability-migration`). |

- **Never edit** a vendored file or a generated copy: `scripts/sync-agent-skills.sh --check` fails when they drift.
  Put repository rules in the guides, in a hand-written agent, or in an overlay.
- **Hand-written agents** in `.claude/agents/` (`orleans-specialist`, `csharp-developer`) are ours. Each names its
  upstream source and licence. The sync script never overwrites them.
- **Overlays** in `.agents/skill-overlays/<plugin>/<skill>.md` are ours. They bind a plugin skill to this repository
  (`run-tests` and `scaffold-dotnet-test-project` today). A skill ignores an overlay whose `core`,
  `binding-revision`, or `mode` doesn't match, so `scripts/check-skill-overlays.sh` fails when they drift. Re-review
  the overlay when an update bumps a skill's `binding-revision`.
- **Pins.** An entry pins its SHA to a release tag (`tag`, which must point at the SHA) or, when upstream has no
  usable tags, to a branch (`ref`, which must contain the SHA). Keep `repository`, `tag` (or `ref`), and `sha`
  adjacent and in that order.
- **Licences.** The sync script accepts MIT entries only, and checks the upstream licence on every sync.
- **To update,** bump `tag` and `sha` (only `sha` for a `ref` entry), run `scripts/sync-agent-skills.sh`, and commit
  the result. Reviewers read the prompt diff of every update. Vendored skills are never auto-merged.
- **Vendored file-based apps,** such as the `find-untested-sources` Roslyn engine, build under
  `.agents/Directory.Build.props`, `.agents/Directory.Build.targets`, and `.agents/Directory.Packages.props`, not the
  root ones. Vendored code can't be edited to follow our analyzers, and central package management rejects a
  `#:package` version. These files keep NuGet audit as errors and a lock file per script in `.agents/locks/`. Don't
  add `NoWarn` or a lower audit level there. An update that changes a script's `#:package` version needs its lock
  file regenerated (see [Commands](commands.md#vendored-files)).
