# Reviewing

How to review a PR, diff, or patch here. A review reports findings; it changes no files unless asked to.

## Who does the work

- **Claude Code:** use the built-in `/code-review` and `/security-review` commands with the checklist below. Orleans
  design questions go to `orleans-specialist` (see [Orleans](orleans.md#who-does-the-work)), and an in-depth test
  quality audit to `test-quality-auditor` (see [Testing](testing.md#testing-with-agents)).
- **Other agents:** apply the checklist below.
- The rules live in the guides. This checklist only points at them, so change a rule in its guide first.

## How to report

- Rank findings by severity: a bug or a broken rule first, then risk, then clean-ups.
- For each finding: the file and line, what's wrong, a concrete case where it goes wrong, and the rule or guide it
  breaks.
- Separate what the change introduces from what was already there.
- Say what you checked and found nothing in, so the author knows what was covered.
- Never post a review in public that describes a vulnerability. Report it as [`SECURITY.md`](../../SECURITY.md) says.

## Checklist

**Scope and process** ([Git](git.md))

- One logical change. The PR title and every commit are Conventional Commits with a first line of 72 characters or
  fewer. The issue is referenced, the commands run are listed, and a security-relevant change has a **Security**
  section.

**Tests** ([Testing](testing.md))

- New behaviour has a test, and a fix has a regression test. Test names follow `Given…When…Then…` in PascalCase,
  with no underscores.
- No skipped, deleted, or weakened tests, and every changed expectation is explained.
- No wall clock, `Task.Delay`, `Guid.NewGuid`, or `Random` in tests or the code they cover.
- No event fixture is edited, renamed, or deleted. A new event version adds a fixture.
- PostgreSQL behaviour is tested against PostgreSQL, and grain behaviour on TestingHost with deactivation.

**C#** ([C# and .NET](dotnet.md))

- Licence header, file-scoped namespace, `using` inside it, and `global::Orleans…` inside `Escendit.Orleans.*`.
- Public API is minimal, documented, and listed in `PublicAPI.Unshipped.txt`. A change to shipped API is marked
  breaking.
- No suppressions without a justified false positive. `CancellationToken` passed through; no blocking calls.

**Orleans** ([Orleans](orleans.md))

- Commands raise with `RaiseConditionalEvents`, and a lost conflict reloads and runs again within the limit.
- Upcasters are pure, one step, and unchanged once released. Stored events are never rewritten.
- `data` is stored and read back unchanged, and never parsed by the store.
- Time and IDs come from the injected `TimeProvider` and ID generator, created once per raised event.
- The grain works the same under `CustomStorage` and `LogStorage`.
- No `ConfigureAwait(false)`, `Task.Run`, or `Parallel.*` on the scheduler.

**Schema** ([Schema migrations](schema-migrations.md))

- The migration name is `M<yyyyMMddHHmmss><PascalCaseTitle>`, matching its `[Migration]` version, with a `Down()`, and
  an up/down/up test. No merged migration is edited.
- A shape change applies to every catalogued table and updates `Create.JournalTable` in the same PR.
- No DDL at runtime. Table names come only from validated aggregate types; values are parameters.

**Security and dependencies** ([Security](security.md), [Dependencies](dependencies.md))

- No secrets, credentials, or deployment details. Examples use neutral names.
- A new package has a reason, an exact version, updated lock files, and an allowed licence.
- A workflow change keeps `contents: read`, SHA-pinned actions, digest-pinned images, and no `paths` filter on a
  required check.
- No vendored file is edited.

**Performance** ([Performance](performance.md))

- A `perf` change has measured before and after numbers.
