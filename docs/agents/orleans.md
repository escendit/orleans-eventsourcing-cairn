# Orleans

The rules for code that touches Orleans: the `JournaledAggregate` base class, the log-consistency provider wiring,
events and upcasters, startup validation, `Microsoft.Orleans.*` packages, and tests on
`Microsoft.Orleans.TestingHost`.

## Who does the work

- **Claude Code:** delegate to the `orleans-specialist` subagent (`.claude/agents/orleans-specialist.md`), or use the
  `orleans` skill.
- **Other agents (Codex, Copilot, Cursor, …):** read `.agents/skills/orleans/SKILL.md`, then only the reference file
  under `.agents/skills/orleans/references/` that you need, and apply the repository overrides in
  `.claude/agents/orleans-specialist.md`.
- Orleans **design** (the base class's shape, the provider contract, conflict handling, the upcaster pipeline, the
  stored event format) belongs to `orleans-specialist`. `csharp-developer` may implement inside an existing design.
- The vendored skill is generic. Where it suggests something these rules forbid (grain storage providers, streams,
  other databases, preview packages), these rules win.

## One provider name, two providers

A grain written on Cairn is a `JournaledGrain` under one log-consistency provider name (`"Journal"` in the examples).
The application decides what's registered under that name:

- **`CustomStorage`** (`AddCustomStorageBasedLogConsistencyProvider("Journal")`): Orleans calls
  `ICustomStorageInterface<TState, TDelta>` on the grain. `JournaledAggregate` implements it once: read, upcast,
  deserialize, and fold with `Apply`; append through the journal store. This is what Cairn is for.
- **`LogStorage`**: Orleans keeps the whole log in grain storage and never calls the interface. The same grain code
  must still run. Upcasters don't run, the database checks at startup are skipped, and a long log gets slow; the
  README says so for grain authors.

So:

- Never make a grain depend on which provider is registered. No type checks on the provider, and no code path that
  works only under one of them.
- Grain code never calls the journal store directly. It raises events; the provider persists them.
- Tests that cover grain behaviour run under both providers (see [Testing](testing.md#kinds-of-tests)).

## Conditional raises

- Commands raise with `RaiseConditionalEvents`, never `RaiseEvent` or `RaiseEvents`. An unconditional raise can
  overwrite a concurrent write's decision.
- When a conditional raise returns `false` (another activation or writer appended first), the command calls
  `RefreshNow()` and runs again on the current state, so its rules are checked against what's really stored. Retries
  are bounded by a configurable limit, and running out is an error the caller sees.
- The command's decision is a pure function of the state: no I/O, no clock, no ID generation inside it. The metadata
  is created once when the event is raised and reused on every retry.
- The journal store reports a conflict as `false`, never as an exception: the stream isn't at the expected version,
  either because another writer took one of the versions (a unique-key violation on `(organization, aggregate_id,
  version)`) or because the stream hasn't reached it (as after an erasure). Nothing of the append is stored, and no
  stream ever has a gap. Every other database error throws, including a duplicate event `id`.

## Events and upcasting

- An event's stored identity is its CloudEvent `type` (`com.example.sales.order.placed.v2`), not its CLR type name.
  `[Aggregate("sales.order")]` names the stored aggregate type, so renaming a class never changes stored data.
- The trailing `v<N>` of the type is the **major** version. A new **minor** version (a new optional property) needs no
  upcaster: older minors deserialize into the current type. A breaking change to the shape is a new major.
- **Upcasters** are pure: the stored event in, the next major out. No I/O, no clock, no injected services, no
  randomness, and no exceptions for valid input.
- Each upcaster is one step, from `v<N>` to `v<N+1>`. They chain to the current major, and run after the read and
  before `Apply`. Never write an upcaster that skips a version, and never change an existing one: a stored event must
  always upcast the same way.
- **Stored events are never rewritten.** No migration, tool, or test changes a stored row to a newer shape. Upcasting
  happens on every read.
- `Apply` is pure and total: it folds an event into the state, and never throws for an event that was accepted. It
  gets each event in its `IJournalEnvelope<TEvent>`, whose metadata is an allowed input: it's the same when the event
  is raised and when it's read back. The version and `recorded_at` aren't in it, on purpose
  ([ADR 0011](../decisions/0011-give-the-state-a-typed-envelope.md)).
- A grain is `partial`, and its state has a public `Apply` for each event, taking the event or its envelope. The
  Cairn source generator writes the grain's `Apply` from them, and a missing or ambiguous one fails the build
  (`CAIRN001` to `CAIRN006`). Don't override `Apply` to get around a diagnostic; fix the state.
- A journal aggregate never calls Orleans' `RaiseEvent` family or `ConfirmEvents`: the analyzer fails the build
  (`CAIRN007`). Raise with `Execute`.
- The checks at startup (every event type registered, no event from outside its base type's assembly for a generated
  `Apply`, a path from every older major to the current one, no `type` mapped to two CLR types, no aggregate type used
  by two grains) stop the silo on failure. Don't turn one into a
  warning.
- Then, for the grains under `CustomStorage` only, `JournalStartupValidator` checks the journal through the store's
  `IJournalValidator`, which only reads and only reports, and, for the grains that take snapshots, the snapshot store
  through its `IJournalSnapshotValidator`. Something missing (a table, catalog row, column, right, a schema too old,
  the journal validator, or a snapshot store or its validator) stops the silo, and never becomes a warning. Excess
  rights follow `EventJournalOptions.PrivilegeCheck`; an aggregate type in the journal that the build doesn't register
  is a warning. An unavailable journal is retried on the injected `TimeProvider`, within `StartupRetryTimeout`. The
  outcome is the health check `cairn-journal` (see
  [ADR 0002](../decisions/0002-ship-a-journal-health-check.md)).

## Event data

Cairn stores `data` exactly as given and never interprets it.

- `data` is the System.Text.Json output of the event's source-generated `JsonTypeInfo`, stored in a `json` column
  (not `jsonb`), and read back as the same bytes.
- The journal store never parses, normalizes, reorders, filters, or indexes `data`, and no SQL reads inside it.
- Only the grain's registry deserializes `data`, after reading it and before upcasting.
- The other CloudEvent attributes (`id`, `source`, `type`, `datacontenttype`, `dataschema`, the trace context, and
  the actor as `authtype` and `authid`) are columns of their own, stored as written. They're UTF-8 in any script,
  but hold no NUL or lone surrogate, which `text` can't store. `source`, `type`, `dataschema`, `dataref`,
  `traceparent`, and `authtype` hold no white space, and `authid` and `partitionkey`, when set, aren't empty or only
  white space. `datacontenttype` (`application/json; charset=utf-8`) and `tracestate` may hold white space. The
  journal store rejects anything else with an `ArgumentException`.
- An event's JSON is a stored format, never rewritten. Write events and their `JsonSerializerContext` as the README's
  [JSON for stored events](../../README.md#json-for-stored-events) describes, and as `tests/Orleans/Shared/Sales`
  does: explicit `[JsonPropertyName]` on every property, enums as strings, `WhenWritingNull`, and required parameters
  and nullable annotations respected. Cairn documents these rules but doesn't enforce them.

## Snapshots

Snapshots follow [ADR 0004](../decisions/0004-store-snapshots-as-a-cache-of-state.md). A snapshot is a cache of the
state, never the source of truth.

- They're opt-in per aggregate type, with `WithSnapshots`. Without it, nothing of this runs.
- A snapshot is the **confirmed** state at the **confirmed** version: Orleans' `State` and `Version`, never
  `TentativeState`, which in a reentrant grain can hold another call's events that aren't stored yet.
- `ReadStateFromStorage` starts from the stream's snapshot only if its state version, state hash, and event id all
  match, and reads the events after it. A snapshot is never upcast or repaired.
- Fall back to a full replay only for a **data or runtime** condition on one stream: no snapshot, a stale one, data
  that isn't a state, or a failed snapshot read. A **configuration** problem (no snapshot store, no snapshot
  validator, a missing table, column, or right) stops the silo at startup, and never becomes a fallback.
- A snapshot write never fails a command or a read, and is never in the append's transaction. After a command it's
  awaited; after a read it's queued to the silo's `JournalSnapshotWriter`, in the background.
- The state is serialized on the grain's scheduler, before anything else can change it. The JSON is the copy.
- `TakeSnapshot()` and every snapshot hook do nothing unless the state was read through `ReadStateFromStorage`, so
  they do nothing under `LogStorage`, with no check of the provider.
- Logs and telemetry about snapshots name the aggregate type and the error's type only, never an exception's
  message, an organization, or an aggregate id.

## Time and IDs

- Inject `TimeProvider` and the ID generator. Never call `DateTime.UtcNow`, `DateTimeOffset.UtcNow`, `Guid.NewGuid`,
  `Guid.CreateVersion7()` without a time, or `Random` in the packages.
- An event's `id` is a UUIDv7 from the injected generator, created once when the event is raised, and reused on every
  retry. Never a database default.
- `occurred_at` and `raised_at` come from the injected `TimeProvider`, truncated to microseconds when the event is
  raised, so they round-trip through `timestamptz`. `recorded_at` comes from the database, at commit.

## Organization

- A grain key is `<organization>/<aggregate-id>`. The organization comes from the key, and a key without one is
  rejected.
- Keys are UTF-8 in any script, not ASCII only. Orleans limits neither part, so Cairn does: the organization and the
  aggregate id are each at most 256 bytes in UTF-8, so the journal's primary key index always holds the row, and
  neither holds a NUL (PostgreSQL's `text` can't) or a lone surrogate (it has no UTF-8 form, and Orleans silently
  changes it). The organization holds no `/`; the aggregate id may. The journal store rejects any other key with an
  `ArgumentException`.
- An event for another organization is rejected. Every journal query filters by organization.
- Examples and tests use neutral organizations, such as `org-01`.

## Scheduler

Cairn's code runs on the Orleans scheduler, inside grain turns.

- No `ConfigureAwait(false)`, `Task.Run`, `Task.Factory.StartNew`, `Parallel.*`, or blocking calls (`.Result`,
  `.Wait()`, `GetAwaiter().GetResult()`).
- No static mutable state, and no state shared across activations outside what Orleans provides.
- **The one exception is `JournalSnapshotWriter`**, the silo's queue of background snapshot writes (ADR 0004). It's a
  silo singleton and lifecycle participant, and its writers start from the silo lifecycle, at
  `ServiceLifecycleStage.ApplicationServices`, so they run outside any grain's scheduler, still without `Task.Run`. A
  grain only queues a write, which never blocks, and reads whether a queued write is done; it never awaits it or runs
  a continuation on it. Don't add other background work to grains, and don't widen this exception without an ADR.

## Packages

- Every `Microsoft.Orleans.*` package uses `$(OrleansVersion)` (see [Build → Versioning](build.md#versioning)).
- No alpha, preview, or experimental Orleans packages, such as `Microsoft.Orleans.Journaling*` or
  `Microsoft.Orleans.DurableJobs*`.

## Testing with TestingHost

- Grain behaviour is tested on `Microsoft.Orleans.TestingHost` (`InProcessTestClusterBuilder`), in the integration
  test project, with PostgreSQL from the assembly fixture.
- Cover activation, deactivation, and reactivation (replay from the journal), not only the happy path.
- Cover a command that loses a conflict: it reloads, runs again, and is accepted or rejected on the current state.
- Give each test its own organization or aggregate id, so tests run in parallel.
- See [Testing](testing.md) for naming, fixtures, and test doubles.
