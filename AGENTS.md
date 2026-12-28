# AGENTS.md

Guidance for coding agents (Claude Code, Codex, Copilot, Cursor, …) and humans working in this repository. This file
holds the rules for every change. The guides in [`docs/agents/`](docs/agents/) hold the details: read the ones the
[table below](#guides) names for your task before you start.

`CLAUDE.md` is a symlink to this file. Keep it a symlink, and keep agent guidance here and in `docs/agents/`.

## Project

Cairn is an event journal for Orleans `JournaledGrain`s, used through the `CustomStorage` log-consistency provider, on
PostgreSQL. Six NuGet packages share one version, the Orleans version they're built against. Apache 2.0 (see
`LICENSE`); new files and dependencies must be compatible with it.

| Path | Purpose |
| --- | --- |
| `src/Orleans/Escendit.Orleans.EventSourcing.Cairn` | The grain base class, the upcaster pipeline, the Orleans wiring. |
| `src/Orleans/Escendit.Orleans.EventSourcing.Cairn.PostgreSQL` | The journal store. |
| `src/Orleans/Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Migrations` | The migrations and `Create.JournalTable`. |
| `src/Orleans/Escendit.Orleans.EventSourcing.Cairn.Relay` | The relay, which knows no database. In development for v2. |
| `src/Orleans/Escendit.Orleans.EventSourcing.Cairn.Relay.PostgreSQL` | The relay's PostgreSQL strategy. In development for v2. |
| `src/Orleans/Escendit.Orleans.EventSourcing.Cairn.Relay.Nats` | The relay's NATS JetStream publisher. In development for v2. |
| `src/Orleans/Escendit.Orleans.EventSourcing.Cairn.Generators` | The source generator that writes a grain's `Apply`, and the `Execute` analyzer. Packed into the core package, not a package of its own. |
| `tests/Orleans/` | Unit tests (`*.Tests`) and integration tests (`*.IntegrationTests`). See [`tests/AGENTS.md`](tests/AGENTS.md). |
| `benchmarks/Orleans/` | BenchmarkDotNet benchmarks. Built in CI, never run there. |
| `docs/agents/` | The guides. `docs/decisions/` holds the architecture decision records. |
| `.agents/`, `.claude/` | Vendored agent skills and plugins, our overlays, and Claude Code subagents. |

This repository describes how to develop Cairn and how to build on it. It never describes a particular deployment: no
host names, organization names, connection strings, or customer data, in code, tests, docs, or commit messages.
Examples use neutral names, such as the event type `com.example.sales.order.placed.v1` and the organization `org-01`.

## Working principles

1. **Understand before changing.** Read the code, its tests, the issue, and the guides for the area before you edit.
2. **Keep changes small and focused.** One logical change per commit and per PR. Don't reformat or refactor unrelated
   code, and match the conventions of the code around you.
3. **Test first.** A change in behaviour starts with a failing test, and a bug fix with a test that reproduces it (see
   [Testing](docs/agents/testing.md)). Build and run the tests before you call a task done. If you can't run them,
   say so.
4. **Don't guess.** If a requirement is ambiguous, or the guidance doesn't cover the case, ask instead of inventing
   behaviour. A command you need that isn't in [Commands](docs/agents/commands.md) is a blocker to report, not
   something to work out from the project files.
5. **Precedence.** When guidance conflicts, the first source in this list wins:
   1. a nested `AGENTS.md`, for files under its directory;
   2. this file and the guides in `docs/agents/`;
   3. [`docs/design.md`](docs/design.md), the design and the reasons behind it;
   4. vendored skills, agents, and plugins in `.agents/`.

   The hand-written agents in `.claude/agents/` and the overlays in `.agents/skill-overlays/` apply these rules to one
   agent or skill. They win over the vendored files, never over the guides. When two sources disagree, follow the
   higher one and point out the conflict.

## Rules that must never be missed

- **Safety.** Don't run destructive commands (`rm -rf`, `git reset --hard`, `git clean`, deleting branches, dropping a
  database you didn't create) without explicit confirmation. Don't send repository content or personal data to an
  external service unless asked to.
- **Never lower a gate to get green.** No skipped, deleted, or weakened tests; no `#pragma warning disable`,
  `[SuppressMessage]`, or `NoWarn` to silence a finding; no lower analyzer severity or `NuGetAuditLevel`; no
  `--no-verify` or unsigned commits; no scanner allowlist entry for a real finding. Fix the cause, or stop and report
  it. See [Security → Rules for agents](docs/agents/security.md#rules-for-agents).
- **Secrets.** Never commit secrets, tokens, keys, certificates, or connection strings with credentials, not even in
  tests or docs. If one is committed, rotate it first (see [Security → Secrets](docs/agents/security.md#secrets)).
- **Vulnerabilities** are reported privately, as [`SECURITY.md`](SECURITY.md) describes. Never in a public issue, PR,
  commit message, or discussion. If you find one while working, stop and report it.
- **Dependencies.** Add one only with a reason in the PR, an exact version, updated lock files, and a licence on the
  allow-list. Actions are pinned by SHA, images by digest, tools by checksum (see
  [Dependencies](docs/agents/dependencies.md)). Never edit vendored files.
- **Git and PRs.** Never commit to `main`. Every commit is signed and every commit message and PR title is a
  Conventional Commit with a first line of 72 characters or fewer. Reference the issue, list the commands you ran
  and their results, and add a **Security** section when the change is security-relevant (see
  [Git](docs/agents/git.md)).

## Guides

| Guide | Read it when you |
| --- | --- |
| [Commands](docs/agents/commands.md) | build, test, pack, or run a script; need any command at all |
| [Build](docs/agents/build.md) | change `Directory.*.props`, versioning, analyzers, CI, releases, or a shell script |
| [Git](docs/agents/git.md) | commit, open a PR, or run unattended |
| [Security](docs/agents/security.md) | handle secrets, rely on a check, change a workflow, or find a vulnerability |
| [Dependencies](docs/agents/dependencies.md) | add or update a package, action, image, tool, or vendored skill |
| [C# and .NET](docs/agents/dotnet.md) | write or review C# |
| [Orleans](docs/agents/orleans.md) | touch grains, the log-consistency provider, events, upcasters, or TestingHost |
| [Schema migrations](docs/agents/schema-migrations.md) | add or change a migration, the journal tables, or `Create.JournalTable` |
| [Testing](docs/agents/testing.md) | write, fix, run, or audit tests, or add event fixtures |
| [Reviewing](docs/agents/reviewing.md) | review a PR, diff, or patch |
| [Performance](docs/agents/performance.md) | work on a measured slowdown, a benchmark, or a slow build |
| [Architecture decisions](docs/agents/architecture-decisions.md) | make a change that may need an ADR, or write one |

Keep this file and the nested `AGENTS.md` files short: on the way to any directory, they must fit in 32,768 bytes
together (`scripts/check-agents-md-size.sh`). Details go in a guide.
