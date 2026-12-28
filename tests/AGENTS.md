# tests/AGENTS.md

Rules for everything under `tests/`, on top of the root [`AGENTS.md`](../AGENTS.md). The details are in
[Testing](../docs/agents/testing.md); read it before you write, fix, or audit tests.

- **Test first.** A failing test before the code, and a regression test before a fix. Confirm it fails for the
  expected reason.
- **Names:** test classes are `<TypeUnderTest>Tests`, and test methods `Given<Context>When<Action>Then<ExpectedResult>`, in
  PascalCase with no underscores (CA1707 is an error here too). Both have an XML `<summary>`.
- **Where:** unit tests, with no I/O, in the unit test project of the package under test:
  `Orleans/Escendit.Orleans.EventSourcing.Cairn.Tests` for the three journal packages, and
  `Orleans/Escendit.Orleans.EventSourcing.Cairn.Relay.Tests`, `….Cairn.Relay.PostgreSQL.Tests`, and
  `….Cairn.Relay.Nats.Tests` for the relay's,
  which never reference the core package. Tests that need PostgreSQL or a silo go in
  `Orleans/Escendit.Orleans.EventSourcing.Cairn.IntegrationTests`, on the assembly's PostgreSQL fixture and
  `Microsoft.Orleans.TestingHost`. Each test uses its own database, schema, organization, or aggregate id. Code the
  test projects share goes in the `Orleans/Shared` library, which has no xUnit and no tests.
- **Event fixtures** in `Fixtures/Events/` are never edited, renamed, or deleted once merged. A new event version adds
  a new fixture. If the code can't read an old fixture, fix the code.
- **Doubles:** hand-written fakes first. NSubstitute only when proposed in the PR. No Moq, FakeItEasy, or assertion
  libraries; use xUnit's `Assert`.
- **Deterministic:** no wall clock, `Task.Delay`, `Thread.Sleep`, `Guid.NewGuid`, or `Random`. Pass
  `TestContext.Current.CancellationToken` to async calls.
- **Never** skip, delete, or weaken a test to get green, or retry a failing test until it passes. A run without a
  container runtime is **blocked**, not failed. An on-demand test (`Explicit = true`) is only for an end-to-end check
  next to a deterministic test that runs in CI (see [Testing](../docs/agents/testing.md#kinds-of-tests)).
- **Commands** are in [Commands](../docs/agents/commands.md). Agents use the scoped run in
  [Agent runs](../docs/agents/commands.md#agent-runs).
- Values are neutral: organizations like `org-01`, event types like `com.example.sales.order.placed.v1`.
