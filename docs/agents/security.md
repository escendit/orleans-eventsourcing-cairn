# Security

Secrets, which checks protect `main` today, the rules agents follow, and the rules for workflows.

Report vulnerabilities as [`SECURITY.md`](../../SECURITY.md) describes: privately, through GitHub's private
vulnerability reporting. Never in a public issue, PR, commit message, or discussion.

## Gate status

Not every check blocks a merge. Each gate has one of these states:

- **Enforced:** it runs, and a failure blocks the merge or the push.
- **Runs:** it runs, but a failure doesn't block the merge, because it isn't a required check. Treat a red result as
  blocking anyway.
- **Planned:** it doesn't run yet. The rule that describes it is the target, not a protection.

| Gate | Status | Enforced when |
| --- | --- | --- |
| Pull request required for `main`; no force-push, deletion, or merge commits; squash through the merge queue (`main` ruleset) | Enforced | — |
| Signed commits on `main` (`main` ruleset, see [Git → Signed commits](git.md#signed-commits)) | Enforced | — |
| Analyzers, `TreatWarningsAsErrors`, NuGet audit, locked restore (the build, `ci.yml` → `Build, test, pack`) | Enforced | — |
| Required checks in the `main` ruleset: `ci.yml` (`Build, test, pack`, including the `AGENTS.md` size check, `Secret scan`, and `Lint`), `codeql.yml` (`Analyze (C#)`), `dependency-review.yml` (`Review dependencies`, `Licence allow-list`), `conventional-commits.yml` (`PR title`, `Commit messages`, `Checker tests`), `agent-skills.yml` (`Vendored agent skills`) (see [Build → CI](build.md#ci)) | Enforced | — |
| `sonar.yml` (`SonarQube Cloud analysis`) | Runs | Never: it doesn't run in the merge queue, so it can't be a required check |
| The deny-list check that keeps deployment details out of the repository (`ci.yml` → `Lint`, see [Deployment details](#deployment-details)) | Enforced | — |
| Betterleaks and the commit message checker as local hooks (`.pre-commit-config.yaml`) | Runs locally | Never: local hooks are opt-in. CI is the gate |

- The ruleset has no bypass actors. Don't ask for a bypass to get a change through.
- Update this table in the same PR that adds, removes, or turns on a gate, and in the PR that changes a gate in the
  repository settings.
- A rule that says a check "fails CI" describes the check. This table says whether it blocks a merge today. Where
  they disagree, the table wins.

## Secrets

- Never commit secrets, tokens, keys, certificates, or connection strings with credentials, not even in tests,
  samples, or docs. Use obviously fake placeholders. Locally, use environment variables or `dotnet user-secrets`; in
  CI, GitHub Actions secrets, or better, OIDC with no stored secret at all.
- Cairn's options never hold credentials. The journal store takes its `NpgsqlDataSource` from dependency injection.
- Tests use the throwaway credentials Testcontainers generates, never a fixed password for a real server.
- Betterleaks scans every commit through the pre-commit hook (`pre-commit install`, see
  [Commands](commands.md#secrets)). `.gitleaks.toml` extends the built-in rules, and Betterleaks never loads it by
  itself, so always pass `--config .gitleaks.toml`.
- For a false positive, add a narrow `filter` to `.gitleaks.toml` with a comment saying why, or put
  `betterleaks:allow` on that line. Never turn a rule off.
- If a real secret is committed, **rotate it first**, then tell the maintainers (see
  [`SECURITY.md`](../../SECURITY.md)). Removing it from history isn't enough, and needs a force-push, so it needs
  explicit approval.
- Keep the Betterleaks version in `.pre-commit-config.yaml` the same as in CI.

## Deployment details

This repository never describes a particular deployment (see [`AGENTS.md`](../../AGENTS.md#project)). The `Lint` job
in `ci.yml` runs `scripts/check-deny-list.sh`, which fails when a tracked file's content or path, or a commit message
in the pull request, the merge group, or the push, contains a term from the deny-list. It runs on every pull request,
in the merge queue, and on pushes to `main`, with no `paths` filter.

- The deny-list is the `DENY_LIST` Actions secret, never a file in the repository, so the list doesn't publish what
  it guards. It's a secret and not a variable because GitHub prints a step's environment in its log and masks only
  secrets. One term per line; blank lines and lines starting with `#` are ignored; terms match as fixed strings,
  ignoring case.
- The checker never prints a term or a matching line, only the location (`path:line`, a path with each term replaced
  by `[redacted]`, or a commit). Keep it that way: the logs are public.
- An empty or missing list fails the check. A pull request from a fork gets no secrets, so its `Lint` job fails; a
  maintainer reruns the change from a branch in this repository.
- When the check fails, replace the term with a neutral name (`org-01`, `com.example.sales.order.placed.v1`,
  `example.com`). A term in a commit message needs a reworded commit. Never weaken or remove a term to get green.
- Maintainers change the list in the repository settings. To run the check locally, pass a list kept outside the
  repository: `scripts/check-deny-list.sh --list <file>` (see [Commands](commands.md#deployment-details)).

## Rules for agents

- **Don't disable, suppress, or bypass a check to make a change pass.** That covers analyzers, tests, NuGet audit,
  CodeQL, dependency review, secret scanning, commit signing, and the hooks. Bypasses include:
  - `#pragma warning disable`, `[SuppressMessage]`, or `NoWarn` for a real finding;
  - a lower severity in `.globalconfig` or `.editorconfig`, or a lower `NuGetAuditLevel`;
  - a skipped, deleted, or weakened test, or a filter that leaves out a failing one;
  - `git commit --no-verify`, `--no-gpg-sign`, or `-c commit.gpgsign=false`;
  - a scanner allowlist entry for a real finding.

  A suppression is acceptable only when the finding is a false positive: local (`#pragma` around the lines, or
  `[SuppressMessage]` with a `Justification`), and explained in the PR.
- **A gate that only runs isn't a protection.** Check [Gate status](#gate-status) before you rely on one. Do the check
  yourself (review your diff for secrets, check a new dependency's licence and advisories), and say in the PR what
  you checked by hand.
- **SQL.** Values are always parameters. A table name comes only from an aggregate type that was validated against
  `^[a-z][a-z0-9_]*$` and quoted, never from input at runtime (see [Schema migrations](schema-migrations.md)). CA2100
  is an error; don't suppress it.
- **Least privilege.** Cairn never needs more than `SELECT` and `INSERT` on a journal table at runtime, and more than
  `SELECT`, `INSERT`, and `UPDATE` on a snapshot table. Don't add code that needs `UPDATE` on a journal table,
  `DELETE`, `TRUNCATE`, or DDL, except the organization erasure, which deletes. The silo never needs `DELETE` on a
  snapshot table, and a snapshot write is never in the append's transaction.
- **Snapshots are an organization's data**, derived from its events: they're erased with them, never logged, and logs
  and telemetry about snapshots carry the aggregate type only, never an exception's message, which may name the
  organization or the aggregate.
- Don't add a dependency, action, image, or tool without pinning it (see [Dependencies](dependencies.md)) and a
  reason in the PR.
- Add a **Security** section to the PR description for a change to input handling, SQL, secrets, permissions,
  dependencies, workflows, or the build or release configuration.
- If you find a vulnerability, stop and report it privately as [`SECURITY.md`](../../SECURITY.md) describes. Don't
  describe it in a public issue, commit message, or PR.

## Workflows

Any workflow in this repository can get an OIDC token, so a change to a workflow is security-relevant.

- `permissions: contents: read` at the top. Grant more only per job, and only what that job needs.
- Pin every action to a full commit SHA, with the version in a comment: `uses: actions/checkout@<sha> # v7.0.1`.
  Update the SHA and the comment together.
- Pin container images to a tag and a digest (`image:<tag>@sha256:<digest>`), and downloaded tools to a version and
  a SHA-256 checksum. .NET tools go in `.config/dotnet-tools.json` with an exact version.
- No `paths` filter on a required check: a required check that a filter skips stays pending forever.
- Never interpolate untrusted input (a PR title, a branch name, a commit message) into a `run:` script. Pass it
  through an environment variable.
- No `pull_request_target` that checks out the PR's code.
- Publishing uses OIDC (trusted publishing, attestations), never a stored API key.
