# Testing

How tests are written, named, and run, the committed event fixtures, test doubles, and the rules for agents that
write or fix tests. The commands are in [Commands](commands.md). [`tests/AGENTS.md`](../../tests/AGENTS.md) holds the
short version for work under `tests/`.

## Test first

Every change that adds or changes behaviour starts with a test.

1. **Red:** write a failing test that captures the requirement, or reproduces the bug.
2. Run it, and confirm it fails *for the expected reason*: not a compile error or a broken setup.
3. **Green:** write the smallest implementation that makes it pass.
4. **Refactor** while every test stays green.

A bug fix always starts with a regression test that reproduces the bug, and keeps it.

**Done** means: the new or changed behaviour is covered by tests, and the full local gate (see
[Commands](commands.md#build-and-test)) passes. If the integration tests can't run (no container runtime), say so in
the PR.

## Conventions

- **Framework:** xUnit v3 (`xunit.v3.mtp-v2`) on Microsoft.Testing.Platform, added to every `*Tests` project by
  `Directory.Build.props`. No VSTest-only packages or switches: `Microsoft.NET.Test.Sdk`, `xunit.runner.visualstudio`,
  xUnit v2, `--collect`, `coverlet.collector`, or `coverlet.msbuild`. No `Microsoft.Testing.Extensions.CodeCoverage`
  or `--coverage`: its licence isn't on the allow-list. Coverage is `coverlet.MTP`.
- **Assertions:** xUnit's built-in `Assert`. No assertion library without an agreed issue first.
- **Layout:** `tests/Orleans/<Project>.Tests` for unit tests and `tests/Orleans/<Project>.IntegrationTests` for
  integration tests. One unit project covers the three journal packages (`Cairn.Tests`), one the source generator and
  analyzer (`Cairn.Generators.Tests`, which compiles grains in memory and runs them), and each relay package has
  its own (`Cairn.Relay.Tests`, `Cairn.Relay.PostgreSQL.Tests`, `Cairn.Relay.Nats.Tests`), which never references the
  core package. One integration project covers all six. Inside a project, folders mirror the source folders.
- **Shared test code** that the test projects use (test grains, events, scenario drivers) goes in the library
  `tests/Orleans/Shared` (`Escendit.Orleans.EventSourcing.Cairn.Testing`). It isn't a test project and has no xUnit:
  the facts and assertions stay in the test projects that reference it. The library references the core package, so
  the relay's test projects don't reference it: code they share, such as the package version check in
  `tests/Orleans/Shared/Versioning`, is linked as source (`<Compile Include … Link …>`) and left out of the library.
- **Namespaces** match the project under test with a `.Tests` (or `.IntegrationTests`) suffix, plus the folder.
- **Classes** are named `<TypeUnderTest>Tests`, and have an XML `<summary>`.
- **Methods** are named `Given<Context>When<Action>Then<ExpectedResult>`, in PascalCase with no underscores, and have an XML
  `<summary>`:

  ```csharp
  [Fact]
  public void GivenV1FixtureWhenUpcastingThenReturnsV2WithDefaultCurrency()
  ```

  CA1707 (no underscores in identifiers) is an error in test projects too; don't turn it off. Shell tests use the
  same shape in snake case (see [Build → Shell scripts](build.md#shell-scripts)).
- One behaviour per test, with an Arrange / Act / Assert body.
- `[Theory]` with `[InlineData]`, `[MemberData]`, or `TheoryData<…>` for variations, instead of copied tests.
- Pass `TestContext.Current.CancellationToken` to every async API under test.
- **Deterministic:** no `Thread.Sleep`, no `Task.Delay` to wait, no wall clock, no `Guid.NewGuid`, no `Random`. Use a
  fake `TimeProvider`, a fixed ID generator, fixed values, and completion signals.

## Kinds of tests

- **Unit tests** are the default: fast and isolated, with no I/O, network, clock, or shared state. They go in
  `Escendit.Orleans.EventSourcing.Cairn.Tests`. Upcasters, the registry and its startup checks, metadata creation,
  organization parsing, `Execute`'s retry limit, table name validation, and options validation are unit-tested.
- **Integration tests** cover behaviour across the PostgreSQL and Orleans boundaries: the journal store, the
  migrations, the startup validation, and grains on `Microsoft.Orleans.TestingHost`. They go in
  `Escendit.Orleans.EventSourcing.Cairn.IntegrationTests`, and use the PostgreSQL server from the assembly fixture
  (`PostgreSqlContainerFixture`), with an image pinned by digest. The tests that relay to NATS also use a NATS server
  with JetStream, a class fixture (`NatsContainerFixture`), with JetStream streams of each test's own.
  - Each test uses its own database, schema, organization, or aggregate id, so tests run in parallel.
  - Grain tests cover activation, deactivation, replay, and a lost conflict (see
    [Orleans → Testing with TestingHost](orleans.md#testing-with-testinghost)), under both `CustomStorage` and
    `LogStorage` where the behaviour must match.
  - Migration tests run up, down, and up again (see [Schema migrations](schema-migrations.md#tests)).
  - A test may be on demand, `[Fact(Explicit = true)]`, only when it's an end-to-end check that can't be made
    deterministic, such as the relay's loop on a `ClockPump` with a bounded wait, and a deterministic test of the same
    behaviour runs in CI. Its `<remarks>` name that test, and say when to run this one: locally, when the code it
    covers changes (see [Commands](commands.md#build-and-test)). It's never a way to keep a failing test.
- **Benchmarks** aren't tests (see [Performance](performance.md)).

## Event fixtures

Stored events outlive the code that wrote them, so the tests keep a copy of what each event version looks like in the
journal, and check that today's code still reads it.

- A fixture is one stored row of one event version, committed as JSON: every column, with `data` as a string holding
  the exact stored text. It lives at
  `tests/Orleans/Escendit.Orleans.EventSourcing.Cairn.Tests/Fixtures/Events/<aggregate-type>/<type>.<minor>.json`,
  such as `Fixtures/Events/sales.order/com.example.sales.order.placed.v1.0.json`. The name is the CloudEvent `type`,
  which ends in the major, followed by the minor from the row's `dataschema`, so every version has a name of its own.
  The minor is always there, `.0` included.
- Every event version that has ever been released has a fixture. A new major or minor version adds a fixture in the
  same PR.
- **Fixtures are never edited, renamed, or deleted once merged.** A fixture records what's stored in real databases.
  Changing it to make a test pass hides exactly the break the test exists to find. If code can no longer read a
  fixture, the code is wrong.
- The tests upcast each fixture from its version to the current one, and fold every fixture of an aggregate type
  through the upcasters and `Apply`.
- The integration tests also seed each fixture's stream as rows, in SQL, then activate the grain on them, run a
  command, and check that the old rows are unchanged byte for byte. They read the same files, linked into their
  output, through the shared loader `EventFixture` in `tests/Orleans/Shared/Fixtures`.
- Fixtures use neutral values (`org-01`, `com.example.…`), and never data copied from a real database.

## Test doubles

- **Fakes first.** Hand-written in-memory fakes for anything with behaviour or state: the journal store, clocks (a
  `TimeProvider` subclass that returns set times), and ID generators. Keep shared fakes in the test project, in a `Fakes/` folder.
- Never fake PostgreSQL behaviour that matters (transactions, unique-key conflicts, `json` round-trips, time
  precision): test it against the real server in the integration tests.
- If a mock really is the better tool (to verify one interaction, or stub a narrow interface for one test), propose
  **NSubstitute** with `NSubstitute.Analyzers.CSharp` in the PR, pinned in `Directory.Packages.props`, in test
  projects only. No Moq or FakeItEasy.

## Writing and fixing tests with agents

These rules apply to every agent that writes, repairs, or audits tests, including the vendored `dotnet-test` agents.
Where a vendored agent or skill says otherwise, these rules win.

- **Test-first still applies.** Generating tests for existing code is only for backfilling untested code,
  characterization tests before a refactor, or deepening weak tests.
- **Don't encode bugs.** Change an assertion to match the actual behaviour only when the *test* is wrong. If the
  behaviour contradicts the issue, the design, or the Orleans contract, keep the test red and report a suspected bug.
  A suspected security bug follows [`SECURITY.md`](../../SECURITY.md).
- **Commands** come from [Commands](commands.md) only. A missing command is a blocker to report.
- **Research** is read-only, and writes only to `<TESTAGENT_DIR>`, a `mktemp -d` directory outside the repository
  that's deleted afterwards. Pair sources and tests with the `find-untested-sources` Roslyn engine only (see
  [Commands](commands.md#vendored-files)); don't install its tree-sitter engine. Search the targets for
  `Guid.NewGuid`, `Random`, `Task.Delay`, `Thread.Sleep`, and `DateTime`/`DateTimeOffset` `.Now`/`.UtcNow`, and list
  every hit as a follow-up instead of fixing it.
- **Plans** name each test's project, kind, class, and method. A plan with more than one phase, or a new test project,
  waits for approval before implementing. Each phase is one `test(<scope>): …` commit.
- **Running:** restore once, then use the scoped run in [Commands → Agent runs](commands.md#agent-runs). Report one
  outcome for the run and for each failing test:
  - **passed:** every test ran and passed, and at least `<n>` ran. Zero tests, or fewer than `<n>`, is never a pass;
  - **expected red:** a test written before its code fails;
  - **unexpected failure:** a new test fails that was expected to pass;
  - **regression:** an existing test fails;
  - **flaky:** the same test passes and fails without a change. Report both outputs;
  - **blocked:** the toolchain or infrastructure (the pinned SDK, a container runtime) isn't available. Blocked isn't
    failed;
  - **build failure:** with the diagnostic ID and file:line.
- **Baseline:** a failure counts as pre-existing only if it also fails on `main`.
- **Audits** change no files. Report as false confidence: wall-clock time, `Guid.NewGuid`, `Random`, `Task.Delay`, or
  `Thread.Sleep` in tests or the code they cover; PostgreSQL replaced with a mock; grain behaviour tested without
  TestingHost or without a deactivation case; an edited fixture; skipped tests.
- **Never** skip, delete, or weaken a test, and never retry a failing test until it passes. No `Skip`, `[Trait]`
  exclusions, or `--filter-not-*` to get a green run.
- **Edit boundaries:** existing test files are append-only during test generation, test generation doesn't touch
  production code, fixtures are never edited, and never run `git reset`, `git restore`, `git clean`, or `git stash`.
- Explain every changed test expectation in the PR description.

## Testing with agents

Large test work (writing tests at scale, backfilling coverage, auditing test quality, making code testable) runs on
the vendored [`dotnet-test`](https://github.com/dotnet/skills/tree/main/plugins/dotnet-test) plugin in
`.agents/plugins/dotnet-test/`. Its entry point is `test-engineer`, which hands work to the `code-testing-*` agents,
`test-quality-auditor`, and `testability-migration`.

- **Claude Code:** delegate to the `test-engineer` subagent (`.claude/agents/test-engineer.md`). A subagent can't start
  further subagents, so as a subagent it runs its workers' steps inline. For the full pipeline on a large task, start
  a session with `claude --agent test-engineer`.
- **Other agents:** read `.agents/plugins/dotnet-test/agents/test-engineer.agent.md`, and load the skills it names from
  `.agents/skills/<skill>/SKILL.md`.
- The overlays in `.agents/skill-overlays/dotnet-test/` bind `run-tests` and `scaffold-dotnet-test-project` to this
  repository. Change a rule here first, then update the overlay.
- Out of scope: MSTest (`writing-mstest-tests` comes with the plugin, but this repository uses xUnit v3), and
  framework migrations.
- Tests on TestingHost go to `orleans-specialist`.
