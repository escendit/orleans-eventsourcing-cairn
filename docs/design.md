# Design

How Cairn is built, and why. This is the design of epic #2, and of version 2's epic #45, with the reasons behind each
decision. The rules that follow from it are in the guides in [`docs/agents/`](agents/), and the decisions taken since
are in the [architecture decision records](decisions/). A change that goes against this document needs an ADR first
(see [Architecture decisions](agents/architecture-decisions.md)).

## What Cairn is

Cairn is an event journal for Orleans `JournaledGrain`s, used through the `CustomStorage` log-consistency provider,
on PostgreSQL. Under `CustomStorage`, Orleans calls `ICustomStorageInterface<TState, TDelta>` on the grain itself to
read its state and to append its events. So Cairn is a grain base class, `JournaledAggregate<TState, TEvent>`, that
implements that interface once, plus a journal store and the migrations for its tables.

Version 1 is:

- the journal: append with optimistic concurrency, and read an aggregate's events in order;
- the upcaster pipeline, which brings events stored in an older shape up to the current one as they're read;
- the checks a silo runs when it starts, and the telemetry of the journal.

Version 2 adds:

- **Snapshots**, opt-in per aggregate type: an activation reads the latest usable snapshot of its state and only the
  events after it, as [ADR 0004](decisions/0004-store-snapshots-as-a-cache-of-state.md) decides. See
  [Snapshots](#snapshots).
- **An outbox relay** that publishes stored events to a broker, at least once and in order per stream, in two new
  packages: `Escendit.Orleans.EventSourcing.Cairn.Relay`, which knows no database, and
  `Escendit.Orleans.EventSourcing.Cairn.Relay.PostgreSQL`. It reads the journal below the oldest running transaction,
  so it never skips an event that commits late, as
  [ADR 0007](decisions/0007-relay-the-journal-through-a-strategy.md) decides. The relay's column and index are opt-in,
  per aggregate type: the application's migrations add them with `Create.RelaySource("sales.order")`, and Cairn's
  migrations change no journal table, so an aggregate type that isn't relayed appends as in version 1
  ([ADR 0009](decisions/0009-make-the-relays-schema-opt-in-per-aggregate-type.md)). A relay reads every catalogued
  aggregate type opted in, or only those listed in `TransactionHorizonOptions.AggregateTypes`, for a role granted only
  some of them with `Create.RelayAccess(role, aggregateTypes)`. A third relay package,
  `Escendit.Orleans.EventSourcing.Cairn.Relay.Nats`, publishes to NATS JetStream through the
  `Escendit.Orleans.Streaming.Nats` stream provider, as stored, and checks each batch against the provider's rules
  first, as [ADR 0012](decisions/0012-relay-the-journal-to-nats-jetstream.md) decides. See [Relay](#relay).

How to move an application from version 1 is in [Upgrading from version 1](upgrading.md).

Still left out:

- **Another database.** The journal store and the relay's strategy are interfaces, `IJournalStore` and
  `IJournalRelayStrategy`, but PostgreSQL is the only database, and the transaction horizon its only strategy.
- **Importing a log** that Orleans' `LogStorage` provider already stored.
- **A dead-letter queue** in the relay: an event that can never be published stops its partition (see
  [Ordering and delivery](#ordering-and-delivery)).
- **Upcasting on publish.** The relay publishes events as stored; a consumer runs the upcasters it needs.
- **Commit order across aggregate types**, which only logical replication would give, and a relay woken by
  `LISTEN`/`NOTIFY` instead of polling.

## Components

```mermaid
flowchart LR
  subgraph deploy[Deployment step, as the migration role]
    CM["Cairn's migrations<br/>AddCairnJournal()"]
    AM["The application's migrations<br/>Create.JournalTable(...)<br/>Create.RelaySource(...)<br/>Create.RelayAccess(...)"]
  end
  subgraph silo[Silo, as the silo role]
    G["Grain<br/>JournaledAggregate#60;TState, TEvent#62;"]
    R["Event registry<br/>and upcasters"]
    S["IJournalStore and IJournalSnapshotStore<br/>PostgreSqlJournalStore"]
    W["Background snapshot writes<br/>JournalSnapshotWriter"]
    V["Startup validation<br/>and health check"]
  end
  E["IJournalEraser<br/>as the eraser role"]
  subgraph relay[Relay host, as the relay role]
    RL["Relay loop<br/>JournalRelayService"]
    RS["Strategy<br/>transaction horizon"]
    RP["Publisher<br/>Orleans Streams or NATS"]
  end
  B[("Broker")]
  subgraph pg[PostgreSQL]
    J[("journals schema:<br/>aggregates, position,<br/>schema_version,<br/>one table per aggregate type")]
    N[("snapshots schema:<br/>one table per aggregate type")]
    RC[("relays schema:<br/>checkpoints")]
  end
  CM --> J
  CM --> N
  CM --> RC
  AM --> J
  AM --> N
  RL --> RS
  RL --> RP
  RS --> J
  RS --> RC
  RP --> B
  G --> R
  G --> S
  G --> W
  W --> S
  V --> S
  S --> J
  S --> N
  E --> J
  E --> N
```

| Package | What it holds | Where it runs |
| --- | --- | --- |
| `Escendit.Orleans.EventSourcing.Cairn` | `JournaledAggregate`, `IJournalEnvelope<TEvent>` and `JournalEnvelope<TEvent>`, the event registry and upcasters, the snapshot settings and the queue of background snapshot writes, the startup validation, the health check, and the telemetry. It carries the source generator and analyzer, under `analyzers/dotnet/cs`. | The silo, and the grains' compiler. |
| `Escendit.Orleans.EventSourcing.Cairn.PostgreSQL` | The journal and snapshot store, its startup checks, and the eraser, on Npgsql. | The silo. |
| `Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Migrations` | Cairn's FluentMigrator migrations, with a version table of their own, and the `Create.JournalTable` and `Delete.JournalTable` helpers. | Wherever the application runs its migrations. |
| `Escendit.Orleans.EventSourcing.Cairn.Relay` | The relay, new in version 2: the relay loop, the publisher interface and the Orleans Streams publisher, and the strategy abstraction. It knows no database, and doesn't depend on the core package. | Any generic host: a process of its own, or beside a silo. |
| `Escendit.Orleans.EventSourcing.Cairn.Relay.Nats` | The relay's NATS JetStream publisher, new in version 2: the mapping of a relayed event to the `Escendit.Orleans.Streaming.Nats` provider's CloudEvent and stream, and the check of each batch against the provider's rules. It doesn't depend on the core package. | With the relay, to relay to NATS. |
| `Escendit.Orleans.EventSourcing.Cairn.Relay.PostgreSQL` | The relay's PostgreSQL provider, new in version 2: the transaction horizon strategy, its checkpoints and leases, and its startup checks, on Npgsql. | With the relay. |

**Why six packages.** The migrations run with the rights to create tables, usually in a deployment step. The silo
runs as a role that may only read and insert, and needs neither FluentMigrator nor DDL. Keeping the migrations in a
package of their own keeps FluentMigrator out of the silo, and keeps the core package free of any database, so a
grain can be tested without one.

The relay is split the way the journal is: one package that knows no database, and one per database. It publishes
events as stored and never upcasts, so it doesn't depend on the core package. A relay never pulls in the silo's
store, and the silo's store never carries relay code
([ADR 0007](decisions/0007-relay-the-journal-through-a-strategy.md#packages)). The NATS publisher is a package of its
own, so that only an application that relays to NATS gets the NATS client and the CloudEvents SDK
([ADR 0012](decisions/0012-relay-the-journal-to-nats-jetstream.md)).

## Versioning

The six packages share one version: the Orleans version they're built against, such as `10.4.2`. A re-release with
our own fixes against the same Orleans version adds a fourth segment (`10.4.2.1`), and a prerelease adds `-rc.N`.
The details are in [Build → Versioning](agents/build.md#versioning).

**Why.** Cairn depends on how Orleans behaves, not only on its API: what `CustomStorage` does after a conflict, which
lifecycle stages exist, and how grain keys are carried. A user can see which Orleans a Cairn release is for at a
glance, and Renovate moves Orleans and the version in one pull request.

## A table per aggregate type

Each aggregate type has a journal table of its own, in the `journals` schema. The application's migrations create it
with `Create.JournalTable("sales.order")`, which derives the table name (`journals.sales_order`) and records it in the
catalog table `journals.aggregates`. Cairn's own migrations create the schema, the catalog, and the shared sequence,
and apply every later change of shape to each table listed in the catalog (see
[Schema migrations](agents/schema-migrations.md)). Cairn's migrations keep a version table of their own
(`public.cairn_version_info` by default), so they never mix with the application's.

Each aggregate type also has a snapshot table, with the same name in the `snapshots` schema
(`snapshots.sales_order`), which `Create.JournalTable` creates with the journal table, and Cairn's migration that
creates the schema creates for every aggregate type already in the catalog
([ADR 0004](decisions/0004-store-snapshots-as-a-cache-of-state.md)).

A journal table has the relay's column and index only once `Create.RelaySource` opts its aggregate type in, in the
application's migrations; `Create.JournalTable` creates it without them
([ADR 0009](decisions/0009-make-the-relays-schema-opt-in-per-aggregate-type.md), and see
[The relay's schema is opt-in](#the-relays-schema-is-opt-in)).

Table names match `^[a-z][a-z0-9_]*$`, are at most 49 bytes long so their constraint names fit PostgreSQL's 63-byte
limit, and aren't `aggregates`, `position`, or `schema_version`, which the schema already uses.

**Why.**

- An aggregate type's events are read by one key, and never joined with another type's. A table each keeps each
  index to the rows it serves, so a busy aggregate type doesn't slow the reads of a quiet one.
- Rights, retention, and maintenance (such as `VACUUM`) can differ per table.
- The application owns its aggregate types, so its migrations create their tables, in the same history as the rest
  of its schema. Cairn owns the shape, so its migrations change every table at once, which the catalog makes
  possible.
- The SQL of each table is built once from the catalogued name and cached. No table name ever comes from a request.

**Alternatives.** One table for every aggregate type, with an `aggregate_type` column: simpler to migrate, but every
index then holds every type's rows, and rights can't be granted per type.

## Keys and ordering

Each row's primary key is `(organization, aggregate_id, version)`, with `CHECK (version > 0)`.

- `version` is an `integer`, as Orleans' version is an `int`. An aggregate's stream holds versions 1, 2, 3, … with no
  gap.
- `position` is a `bigint` from one sequence, `journals.position`, shared by every journal table. It orders events
  across the whole journal. It's never exposed through Cairn's API.

**Why the primary key.** It *is* the optimistic concurrency check. An append writes the next versions after the one
the grain read. If another writer took one of them first, the insert violates the primary key, the whole append rolls
back, and the store reports a conflict as `false`, never as an exception. Every other error throws. So nothing of a
lost append is stored, and no stream ever has a gap.

**Why `position` isn't exposed.** A sequence hands out its numbers when a row is inserted, not when the transaction
commits. Transactions commit in a different order, and a rolled-back one leaves a gap. A reader that took `position`
as a checkpoint ("everything up to 1,042 is read") would skip an event that commits later with a lower number. Reading
the journal by `position` safely needs more than the column, which is the relay's job: it reads below the oldest
running transaction (see [The transaction horizon](#the-transaction-horizon)).

## Rows are CloudEvents

Each row is one event, in the shape of a [CloudEvent](https://cloudevents.io/), stored as written and never
rewritten.

| Column | CloudEvent attribute | Notes |
| --- | --- | --- |
| `id` | `id` | A UUIDv7, `uuid`, unique. See [IDs](#ids). |
| `source` | `source` | `EventJournalOptions.Source`, such as `/sales/order-service`. Required. |
| `type` | `type` | Such as `com.example.sales.order.placed.v2`. Ends in the major version. |
| `datacontenttype` | `datacontenttype` | `application/json`. |
| `dataschema` | `dataschema` | An absolute URI, registered with the event. |
| `partitionkey` | `partitionkey` (Partitioning extension) | Optional. |
| `data` | `data` | The event's JSON. See [Serialization](#serialization). |
| `dataref` | `dataref` (Claim Check extension) | Optional. |
| `organization` | an extension | From the grain key. See [Organization](#organization). |
| `correlationid`, `causationid` | extensions | `uuid`, optional, from the caller's `RequestContext`. |
| `traceparent`, `tracestate` | Distributed Tracing extension | Optional, from Orleans' activity propagation. |
| `authtype`, `authid` | Auth Context extension | The actor that triggered the event. Required. |
| `occurred_at`, `raised_at`, `recorded_at` | `time` is `occurred_at` | See [Three times](#three-times). |

The organization, the aggregate id, and the version come from the stream and the append, not from the event.
`specversion` and `subject` are derived, not stored: `specversion` is the same for every row, and `subject` follows
from the row's key.

**Why CloudEvents.** It's a standard envelope with names for the attributes every event store needs, and a relay can
publish a row as a CloudEvent without translating it. The attributes are columns of their own, not part of `data`, so
the store can check them, and a database query can filter on them without reading the event.

**Why the actor is required.** An event records a decision, and the journal is the record of who made it. An event
with no actor, or with an invented one, would be a hole in that record, so a command called without one is rejected
(`JournalRequestContext.SetActor`).

**Why rows are never rewritten.** A stored event is a fact, and its bytes are the evidence. When an event's shape
changes, upcasters bring the old shape up to date each time it's read (see
[Events and upcasters](#events-majors-and-upcasters)). The silo's role can't update or delete rows anyway (see
[Roles](#roles-and-least-privilege)).

## IDs

An event's `id` is a UUIDv7 in a `uuid` column with a unique index. The grain's injected `IJournalEventIdGenerator`
creates it once, when the event is raised, and the same id is used however many times the append is tried. It's never
a database default. `correlationid` and `causationid` are `uuid` too.

**Why.**

- An id created once names one event. If the same id appeared twice, it would be a bug, and the unique index makes
  the append fail instead of storing a duplicate.
- An id the database created would only exist after the insert, so the grain couldn't know it, and a retried append
  would get a new one.
- UUIDv7 starts with the time, so new ids land at the end of the index instead of all over it.
- Injected, so tests choose the ids.

## Three times

| Column | What it is | Where it comes from |
| --- | --- | --- |
| `occurred_at` | When the event happened: the CloudEvent `time`. | The grain's injected `TimeProvider`, when the event is raised. |
| `raised_at` | When the grain decided to raise it. | The same `TimeProvider`, at the same moment. |
| `recorded_at` | When the journal stored it. | The database, `DEFAULT now()`, at commit. |

`occurred_at` and `raised_at` are truncated to microseconds when the event is raised, so they round-trip through
`timestamptz` unchanged.

**Why three.** They answer different questions, and can differ. Today a grain raises events as they happen, so
`occurred_at` and `raised_at` are equal. A command that records something that happened elsewhere, earlier, would
set them apart. `recorded_at` shows how long an event took to be stored, which a retried append or a slow database
stretches. The two times the grain sets come from the injected `TimeProvider`, so tests control them; the database's
comes from the one clock every silo agrees on.

**Why microseconds.** PostgreSQL's `timestamptz` keeps microseconds, and .NET's `DateTimeOffset` keeps 100-nanosecond
ticks. Without the truncation, the time an activation reads back would differ from the time the grain raised, and a
state built from either would differ.

## Serialization

`data` is the output of System.Text.Json with source generation: the `JsonTypeInfo` registered for the event type. It
is stored in a `json` column, not `jsonb`, as exactly the bytes the serializer wrote, and read back as the same bytes.
The store never parses, reorders, filters, or indexes it. Only the grain's event registry deserializes it, after the
read and before upcasting.

**Why `json`, not `jsonb`.** `jsonb` parses the document and stores it in its own form: it reorders keys, drops
whitespace, and keeps only the last of duplicate keys. The bytes read back wouldn't be the bytes written, so neither a
signature nor a hash over an event would hold. Cairn never queries inside `data`, so `jsonb`'s indexes would buy
nothing.

**Why source generation.** The serializer for each type is built at compile time: no reflection at run time, safe to
trim, and fast to start. Each event type's JSON is fixed by its `JsonSerializerContext`, which the README's
[JSON for stored events](../README.md#json-for-stored-events) explains how to write. Cairn documents those rules but
doesn't enforce them.

## Organization

A grain's key is `<organization>/<aggregate-id>`, such as `org-01/order-0001`. The organization is everything before
the first `/`; the aggregate id, which may hold a `/`, is the rest. A key without an organization fails the
activation. Each part is at most 256 bytes in UTF-8, holds no NUL or lone surrogate, and isn't blank. The aggregate
id is `text`, not a `uuid`.

Every event is stored with the organization of its grain, every journal query filters by organization, and the store
rejects an event for another organization.

`IJournalEraser.EraseOrganizationAsync` deletes every event of one organization from every journal table, in one
transaction. An overload takes a list of aggregate types, and deletes the organization's events from their tables
only, also in one transaction; a listed aggregate type that isn't in the catalog throws, and deletes nothing. Cairn
provides both; when to call them is the application's decision.

**Why the organization is part of the key.** A tenant boundary that lives in the key can't be forgotten: no grain can
be activated without one, and no query reads across two. It's also the first column of the primary key, so an
organization's rows are close together in the index.

**Why erasure is per organization.** It's the unit a request to delete data usually covers: a customer that leaves.
Deleting rows is the one exception to "rows are never rewritten", so it's a separate operation, with a role of its
own, never something a grain can do. An organization can also be erased from some aggregate types only: each is a
whole table, every stream of the organization in it, so it's still a deliberate bulk operation. A single stream is
never erased on its own: that would make the eraser a tool for rewriting one record's history.

**Why the limits.** Orleans limits neither part of a key. PostgreSQL's `text` can't hold a NUL, a lone surrogate has
no UTF-8 form (and Orleans changes it silently), and a B-tree index entry has a maximum size. A key the grain accepts
is a key the store can always write.

## Events, majors, and upcasters

An event's stored identity is its CloudEvent `type`, not its CLR type. The `type` ends in `.v<major>`, such as
`com.example.sales.order.placed.v2`. `[Aggregate("sales.order")]` on the grain names its stored aggregate type.

- A **minor** change, such as a new optional property, keeps the major. Older minors deserialize into the current
  type, with no upcaster.
- A **major** change, such as a renamed or removed property, is a new `type`. The old major stays as a type of its
  own, registered only for reading.
- An **upcaster** turns one major into the next, `v<N>` into `v<N+1>`. They chain up to the current major, and run
  after the read and before `Apply`. They're pure: the stored event in, the next major out, with no I/O, clock, or
  services.

```mermaid
flowchart LR
  row[("stored row<br/>type ...placed.v1<br/>data")] --> des["deserialize with<br/>the v1 JsonTypeInfo"]
  des --> u1["upcaster<br/>v1 → v2"]
  u1 --> cur["OrderPlaced<br/>(current, v2)"]
  cur --> env["JournalEnvelope&lt;OrderPlaced&gt;<br/>with the row's metadata"]
  env --> apply["Apply(state, envelope)"]
  row2[("stored row<br/>type ...placed.v2")] --> des2["deserialize with<br/>the v2 JsonTypeInfo"] --> cur
```

## Folding events into the state

`Apply` receives each event in a typed envelope, `IJournalEnvelope<TEvent>`, with the metadata created when it was
raised ([ADR 0011](decisions/0011-give-the-state-a-typed-envelope.md)). The envelope's runtime type is the event's
exact registered type, such as `JournalEnvelope<OrderPlaced>`, and the interface is covariant, so a state can take the
envelope of one event, or of a type several events derive from.

**Why only the metadata known when the event is raised.** The state is folded from the same event twice: when it's
raised, and when the aggregate is read back. The version and `recorded_at` don't exist yet when the event is raised,
so a state that used them would fold differently on the two paths. The envelope holds only what's identical on both.

**Why a source generator.** The grain's `Apply` dispatches each event to the state's most specific `Apply`. Written by
hand, nothing checks that it covers every event; built with reflection at startup, it would find a missing one only
when the silo starts, and need trimming annotations. The generator, which ships inside the core package, writes the
dispatch as a `switch` when the grain compiles, from the concrete events in the event base type's assembly, the ones
the startup checks require to be registered. A missing or ambiguous `Apply` fails the build. A registered event from
another assembly would reach no case, so the startup checks reject it for a grain with a generated `Apply`. A grain
may still write its own.

The registrations are checked when the silo starts: every event type the grain raises is registered, every older
major has a path to the current one, no `type` maps to two CLR types, and no aggregate type is used by two grains.
A failure stops the silo.

**Why the `type`, not the class.** Classes get renamed and moved; stored events don't. With the `type` and the
aggregate type named explicitly, refactoring the code never changes what's stored, or what can be read.

**Why one step at a time.** Each upcaster is small, and is tested once against a committed fixture of its stored
major. A new major adds one upcaster, and every older major reaches it through the chain, so no existing upcaster is
ever edited. An edited upcaster would change what an old event means.

**Why upcast on read, not migrate.** Rewriting stored events would break the rule that they're never rewritten, take
a long transaction over every row, and leave old and new silos disagreeing during a rolling deployment. Upcasting on
read costs a few nanoseconds per step, next to the quarter of a microsecond it takes to deserialize an event (see
[Benchmarks](benchmarks.md#upcasting-cost-per-event)).

**Why the checks stop the silo.** An event that can't be read keeps its aggregate from activating, and Orleans
retries a failed read without end. A silo that starts with a missing upcaster fails later, on a live request.

## Conflicts

Two activations of one aggregate can run at once, for a short time, such as after a silo fails. Each decides on the
state it read, and both try to append the same next version. One wins; the other gets a conflict.

Grains raise events with Orleans' `RaiseConditionalEvents`, never `RaiseEvent` or `RaiseEvents`. A command that loses
a conflict reloads its state with `RefreshNow()` and runs again, so its rules are checked on the state that's really
stored. Grain authors don't write this loop: `JournaledAggregate.Execute(Func<TState, TEvent[]>)`, Cairn's own method,
runs it, up to `EventJournalOptions.MaxExecuteAttempts` attempts (3 by default), and then throws
`AggregateConflictException`.

**Why.** Issue #8 pinned what Orleans' `CustomStorage` adaptor does when an append returns `false`. An account at
version 5 has a balance of 100, and the rule that the balance never goes below 0. Two activations both loaded
version 5. A withdraws 80, and B withdraws 50.

| | Plain `RaiseEvent` | `RaiseConditionalEvents` |
| --- | --- | --- |
| A appends at version 5 | Succeeds: version 6, balance 20. | Succeeds: version 6, balance 20. |
| B appends at version 5 | Conflict. | Conflict. |
| What Orleans does | Reloads and resubmits B's same event without running B's command again: version 7, balance −30. | Returns `false` and drops B's event. B reloads, runs the command again on balance 20, and rejects it. |

An unconditional raise lets a stale decision through. `WriteConflictTests`, in the unit and the integration tests,
pins both columns, so an Orleans update that changes this behaviour fails the build.

```mermaid
sequenceDiagram
  participant A as Activation A
  participant B as Activation B
  participant J as Journal
  A->>J: read (version 5, balance 100)
  B->>J: read (version 5, balance 100)
  A->>J: append Withdrawn(80) at version 6
  J-->>A: true
  B->>J: append Withdrawn(50) at version 6
  J-->>B: false (conflict)
  B->>J: RefreshNow: read (version 6, balance 20)
  Note over B: the command runs again on balance 20,<br/>and rejects the withdrawal
```

**Why the decision is pure.** It runs again after a conflict, so it must not read a clock, create an id, or call
anything. The metadata is created by `Execute`, once per attempt, outside the decision. Orleans' own `RaiseEvent`
family would skip it, so an analyzer that comes with the package fails the build of a journal aggregate that calls it.

## Snapshots

A snapshot is an aggregate's confirmed state at its confirmed version, as JSON, in a table of its own per aggregate
type: `snapshots.sales_order` beside `journals.sales_order`, one row per stream. It's a cache of what the events fold
into, never the source of truth.

- **Opt-in**, per aggregate type, with `WithSnapshots(typeInfo, stateVersion, every = 1000)`. Without it, nothing
  changes from version 1.
- **Reading.** `ReadStateFromStorage` asks the snapshot store for the stream's snapshot with the build's state version
  and state hash, and checks, in the same statement, that the event it was taken at is still stored. A usable one is
  the state the read starts from, and only the events after it are read, with the same gap check. Otherwise (none,
  another state, another event, data that isn't a state, or a read that fails) the stream is read from its first
  event. Snapshots are never upcast.
- **Writing.** The grain takes one when it's at least `every` events past its last: after a confirmed `Execute`,
  awaited; after a read that replayed that many, in the background; and on request, with `TakeSnapshot()`. The
  write is one upsert, never in the append's transaction, that copies the event's id from the journal row at the
  version, writes nothing without one, and only moves the row forward, or to the build's state.
- **The background queue** is one per silo, bounded, and drained by a few writers that start from the silo lifecycle,
  off the grains' schedulers (`EventJournalOptions.SnapshotQueueCapacity`, `SnapshotWriters`,
  `SnapshotDrainTimeout`). A full queue drops the write; the stream's next read queues it again. When the silo stops,
  it drains for a short, fixed time, then drops the rest.
- **What goes stale.** `state_hash`, a SHA-256 of the state's JSON contract computed when the silo starts, changes
  with the state's shape. `stateVersion`, from the registration, is raised by the grain author when what `Apply` does
  changes. A snapshot of either another hash or another version is ignored.
- **Erasure** deletes an organization's snapshots in the same transaction as its events.

**Why.** An activation costs about 2.5 ms plus a few microseconds per event (see [Performance](#performance)); with
snapshots, it reads at most about `every` events. A failed snapshot costs a replay, never a command, so the snapshot
write is never in the append's path, and a read never fails for a snapshot it could do without. A misconfigured
snapshot store, though, stops the silo at startup: a silo that quietly runs without its snapshots is slow where
nobody looks. See [ADR 0004](decisions/0004-store-snapshots-as-a-cache-of-state.md).

## Relay

The relay publishes stored events to a broker, at least once, in order per stream. It's a `BackgroundService`,
`JournalRelayService`, on any generic host: a process of its own, or beside a silo. It is new in version 2, and
[ADR 0007](decisions/0007-relay-the-journal-through-a-strategy.md) is its design.

```mermaid
sequenceDiagram
  participant L as Relay loop
  participant S as Strategy (transaction horizon)
  participant J as Journal
  participant P as Publisher
  L->>S: claim a partition (an aggregate type)
  S->>J: pg_try_advisory_lock, on a session of its own
  loop while the claim holds
    S->>J: read after the checkpoint, below the oldest running transaction
    S-->>L: a batch, and whether more follows
    L->>P: publish the batch
    P-->>L: done (or throws: retried with backoff)
    L->>S: acknowledge
    S->>J: move the checkpoint
  end
```

### Providers and strategies

A relay has a name, exactly one publisher (`IJournalEventPublisher`), and one **provider**, the database, with one
**strategy** in it, `IJournalRelayStrategy`: how that database hands over its committed events in order. The loop
knows only the strategy. It claims the strategy's partitions, reads each one's batches, publishes them, and
acknowledges each one after it's published. Version 2 has one provider, `Cairn.Relay.PostgreSQL`, with one strategy,
the transaction horizon.

A strategy declares a `RelayOrdering`: `PerStream`, `PerPartition`, or `CommitOrder`. A relay can require a minimum
with `RequireOrdering`, and a strategy that declares less stops the relay when it starts.

**Why a strategy.** The ways to read committed events in order differ between databases more than the ways to append
do, and within PostgreSQL there are several: the transaction horizon, logical replication, an outbox. Each needs
different rights, schema, and checks. A strategy keeps them out of the loop, so another one can be added without
changing how the relay publishes, retries, or reports. A test suite holds every strategy to the same contract: only
committed events, never one behind an acknowledged position, each stream in version order, and at most one instance
per partition.

### The transaction horizon

A journal table that's relayed has a column, `transaction_id xid8 DEFAULT pg_current_xact_id()`, the id of the
transaction that inserted the row, and an index on `(transaction_id, position)`. The relay reads each aggregate type
in that order, after its checkpoint, and only below `pg_snapshot_xmin(pg_current_snapshot())`, the oldest transaction
still running when the statement starts.

**Why it never skips.** Every transaction below the horizon has finished, and every one that commits later has an id
at least that high, so it sorts after any checkpoint the relay has taken. A `position` checkpoint can't promise that
(see [Keys and ordering](#keys-and-ordering)).

**Why each stream stays in order.** An append inserts version N + 1 only once version N is committed, so N's
transaction got its id first. That holds because an append's first write is its first guarded insert. The order is
`PerPartition`: one stable order per aggregate type, which keeps every stream's version order, but isn't commit
order, and there's no order across aggregate types.

**Why it can be late.** The horizon waits for the oldest transaction that holds an id anywhere on the server: a long
migration, a forgotten open transaction, a prepared transaction, another database. Nothing is skipped; it's only
late, and the relay reports how late, and why (see [Telemetry](#telemetry)). The relay itself never holds a
transaction id: its leases are session locks, and its checkpoint writes are short. It polls with backoff, because a
`NOTIFY` in the append's transaction would serialize the commits of every append.

### The relay's schema is opt-in

The relay's column and index are added per aggregate type by `Create.RelaySource("sales.order")`, in the
application's migrations. Cairn's own migration only creates the `relays` schema and `relays.checkpoints`, and
changes no journal table. A relay reads the aggregate types opted in, every one by default, or those listed in
`TransactionHorizonOptions.AggregateTypes`
([ADR 0009](decisions/0009-make-the-relays-schema-opt-in-per-aggregate-type.md)).

**Why.** The column and its index cost an index entry per event on every append. #53 measured that cost as within
the noise (see [Performance](#performance)), but it isn't zero, and an application that never relays an aggregate
type has no reason to pay it, or to lock its tables and build an index over every event when it upgrades. Inside a
migration's transaction, `Create.RelaySource` builds the index with a plain `CREATE INDEX`, right for a new or small
table. In a migration marked `TransactionBehavior.None`, it builds it `CONCURRENTLY`, so appends go on.

### Checkpoints and claims

Progress is kept per relay and aggregate type, in `relays.checkpoints`: the transaction id and the position of the
last published event. A checkpoint moves only after a publish succeeds. A newly catalogued aggregate type is found
the next time the relay reads the catalog, and starts from its first event.

Each instance tries to claim each partition with a session advisory lock, `pg_try_advisory_lock`, keyed by a hash of
the relay's name and the aggregate type, held on a connection of its own. If the connection is lost, so is the claim.
Several instances share the aggregate types between them.

**Why per aggregate type.** Each aggregate type has its own table and index, can be granted on its own, and can be
relayed by another instance. A checkpoint per organization would mean a checkpoint and a lease for every tenant; one
for the whole journal would mean one merged order over every table, which this strategy can't promise anyway.

**Why advisory locks.** They need no table of leases and no expiry: PostgreSQL drops the lock when the session ends,
and a claim checks every `LockCheckInterval` that its connection still holds it. A lock needs a session, though, so
the relay needs a session-mode connection to the primary, never one from a pooler that hands out connections per
transaction, such as PgBouncer in transaction mode.

### Ordering and delivery

**At least once**, in order per stream. A batch is acknowledged only after the publisher completes, so an instance
that stops between the two publishes the batch again when it restarts, and while a lost claim changes hands two
instances may briefly publish the same events. A consumer deduplicates on the CloudEvent `id`, and orders a stream's
events by `aggregateversion`.

A failed publish is retried, the whole batch, with exponential backoff up to a cap, and the checkpoint doesn't move.
There's no dead-letter queue: an event that can never be published stops its partition. It's logged, counted as
retries, and shows as lag.

**Why no dead-letter queue.** A relay that skipped an event would publish a stream with a hole in it, and nothing
downstream could tell. Stopping is visible, and the event is still in the journal when the cause is fixed. An
application that wants a dead-letter queue builds it into its publisher.

**The publishers.** The Orleans Streams publisher, in `Cairn.Relay`, publishes each aggregate's events on one stream,
`StreamId.Create(aggregateType, "<organization>/<aggregate id>")`, and its delivery is the stream provider's: memory
streams lose what's in flight when a silo stops. `Cairn.Relay.Nats` publishes to NATS JetStream through the
`Escendit.Orleans.Streaming.Nats` provider, one stream per event type and aggregate, and checks each batch against
the provider's subject and envelope rules before it publishes any of it
([ADR 0012](decisions/0012-relay-the-journal-to-nats-jetstream.md)).

### The format on the wire

A `RelayedEvent` is a CloudEvent built from the stored row, **as stored, and never upcast**: every stored attribute as
written, the stored bytes as `data`, `specversion` `1.0`, `subject` the aggregate id, and the extensions
`organization`, `aggregatetype`, and `aggregateversion`.

**Why as stored.** The bytes are the evidence (see [Rows are CloudEvents](#rows-are-cloudevents)), a consumer reads the
major from `type`, and upcasting would bring every grain's event registry into the relay. So the relay doesn't depend
on the core package, and a consumer that needs the current major runs the upcasters itself.

### Where it runs, and erasure

The relay runs on any generic host, as a role of its own. It isn't a grain or a grain service: Orleans can briefly run
two activations of a grain (see [Conflicts](#conflicts)), and the relay would run as the silo's role.

Erasure doesn't reach what's published. An event erased before the relay reads it is never published. One already
read into a batch may still be: a failed publish is retried from the batch in memory, without reading the journal
again. One that's already published is outside the journal, in the broker's retention and whatever consumers stored,
which the application erases. Checkpoints don't change.

## Startup validation and health

A silo checks its journal before it becomes active, as a silo lifecycle participant
(`JournalStartupValidator`):

1. **The registrations**, always: see [Events and upcasters](#events-majors-and-upcasters). For a grain that takes
   snapshots, the `JsonTypeInfo` passed to `WithSnapshots` must be for its `TState`.
2. **The database**, only for grains whose provider is `CustomStorage`, through the store's `IJournalValidator`,
   which only reads. Such a grain needs a journal store and its validator, or the silo stops. A store comes with its
   validators: one with nothing to check registers a validator that returns no findings. The validator checks:
   - each grain's table exists, and has its catalog row;
   - every column Cairn uses can be selected;
   - the role may `SELECT` and `INSERT`;
   - Cairn's schema version, from the view `journals.schema_version`, is at least the one the build needs
     ([ADR 0003](decisions/0003-expose-the-schema-version-to-the-silo-role.md)). A newer schema is fine.
3. **The snapshot store**, for the grains among them that take snapshots, through its `IJournalSnapshotValidator`:
   each snapshot table exists, every column can be selected, and the role may `SELECT`, `INSERT`, and `UPDATE`. Such
   a grain needs a snapshot store and its validator, or the silo stops.

Something missing stops the silo, with a message that names the aggregate type and what's missing. Rights the store
doesn't need (`UPDATE`, `DELETE`, `TRUNCATE`, owning a table, superuser; on a snapshot table, `DELETE`, `TRUNCATE`,
or owning it) follow `EventJournalOptions.PrivilegeCheck`:
`Warn` (the default), `Fail`, or `Off`. A catalog row that no grain in the build uses is a warning. A database that
can't be reached is tried again with backoff, within `StartupRetryTimeout`; every other failure stops the start at
once.

The outcome is the health check `cairn-journal`, tagged `startup` and `ready`
([ADR 0002](decisions/0002-ship-a-journal-health-check.md)).

A relay checks its own needs when it starts, through its strategy, connected as the relay is: the schema version,
each journal table it relays and its columns and rights, and `relays.checkpoints`. An error doesn't stop the host:
the relay publishes nothing, and checks again until none is found. A missing relay index is a warning, since the relay
is only slower without it. Each relay has a health check of its own, `cairn-relay:<relay name>`, so two relays in one
host report apart ([ADR 0008](decisions/0008-name-a-health-check-per-relay-and-read-open-transactions-optionally.md)).
It's degraded while a partition is further behind than `JournalRelayOptions.LagThreshold`, and reports that lag on
every probe until the partition catches up
([ADR 0010](decisions/0010-report-a-relays-lag-until-it-catches-up.md)).

**Why.** A misconfigured silo should never take traffic, and a store without its checks is one nobody checked.
Without these checks, a missing table or right shows up as a failed activation on the first request, and Orleans
retries a failed read without end. Excess rights don't break anything, so by default they're a warning, but they're
visible: a silo that could rewrite the journal shouldn't go unnoticed.

## Roles and least privilege

Cairn expects three database roles, never one, and a fourth for a relay:

| Role | Needs | Gets it from |
| --- | --- | --- |
| The migration role | DDL in the database: creates the `journals` and `snapshots` schemas, the tables, and the grants. | The application. |
| The silo's role | `SELECT` and `INSERT` on its journal tables; `SELECT`, `INSERT`, and `UPDATE` on its snapshot tables; `USAGE` on the `journals` and `snapshots` schemas and the `journals.position` sequence; `SELECT` on `journals.aggregates` and `journals.schema_version`. | `Create.JournalTable(type, role: "...")`, and Cairn's migration that creates `snapshots`, for roles granted before it. |
| The eraser's role | `DELETE` and `SELECT` on every journal table and every snapshot table it erases from (all of them, unless it erases by aggregate type), `SELECT` on `journals.aggregates`, `USAGE` on both schemas. | The application. It's never the silo's role. |
| The relay's role | `SELECT` on the journal tables it relays, `journals.aggregates`, and `journals.schema_version`; `SELECT`, `INSERT`, and `UPDATE` on `relays.checkpoints`; `USAGE` on the `journals` and `relays` schemas. Optionally, membership of `pg_read_all_stats`. | `Create.RelayAccess(role)`, or `Create.RelayAccess(role, aggregateTypes)`, in the application's migrations. `pg_read_all_stats` only from the operator. It's never the silo's role or the eraser's. |

Options name an `NpgsqlDataSource` registered in dependency injection, never a connection string or credentials.

**Why.** The journal is the record of what happened. A silo that can only read and insert can't change that record,
even with a bug, or when an attacker controls it. A snapshot is only a cache of state, so the silo may replace one,
but never delete one: the journal alone can always rebuild it. Deleting is rare, deliberate, and done by a separate role, so it
can be audited on its own. The relay only reads the journal, and writes nothing but its checkpoints.

**Why `pg_read_all_stats` is optional.** Without it, PostgreSQL shows a role only its own sessions, so the relay can't
say whose transaction holds its horizon back. The right is read-only but server-wide, and shows every session's query
text, which may hold data. So it's the operator's choice: `Create.RelayAccess` never grants it, and the startup
checks don't report it
([ADR 0008](decisions/0008-name-a-health-check-per-relay-and-read-open-transactions-optionally.md)).

## Telemetry

Cairn reports its spans through an `ActivitySource` and its metrics through a `Meter`, both from
`System.Diagnostics`, named `Escendit.Orleans.EventSourcing.Cairn`. It logs through `LoggerMessage` source
generation. The names are listed in the [README](../README.md#telemetry).

Snapshot reads and writes have spans and metrics of their own, beside the journal's: a snapshot read is a span under
the read it serves, so its cost shows apart from the events' (it grows with the state, not with the stream), and
every read says whether it started from a snapshot. A background write runs after its read has ended, so its span is
the root of a trace of its own, linked to that read. Ignored snapshots are counted by why, and dropped background
writes and the queue's length are measured, because a replay wave after a release that changes `TState` shows up
there first.

The relay reports through the same `ActivitySource` and `Meter` names, which `CairnRelayTelemetry` holds too, since
the relay doesn't reference the core package: a host that collects the journal's gets the relay's. It reports each
publish, its batch size, its retries, and the lag from each event's `recorded_at` to its publish, with the relay's
name and the aggregate type. The transaction horizon adds what holds it back: the age of the oldest committed event it
holds, and the age of the oldest transaction it can see.

**Why `System.Diagnostics`, not OpenTelemetry.** The host picks its exporter. A library that referenced the
OpenTelemetry packages would choose their versions for every silo; `System.Diagnostics` is in the runtime, and
OpenTelemetry collects it by name.

**Why only the aggregate type.** Spans, metrics, and logs carry the aggregate type, and never the organization, the
aggregate id, an event's data, or an exception's message. Those would make metrics high-cardinality, and would put
customer data into a telemetry backend that usually has weaker access controls than the database.

## Provider parity

A grain written on `JournaledAggregate` names its log-consistency provider (`"Journal"` in the examples), and the
application decides what's registered under that name. The same grain code runs under `CustomStorage`, Cairn's
journal, and under `LogStorage`, where Orleans keeps the whole log in grain storage and never calls the journal.
`ProviderParityTests` runs the same commands under both, and compares the results step for step.

**Why.** Grain behaviour can be developed and tested without a database, and the journal stays a storage decision,
not something grain code knows about.

Under `LogStorage`, what Cairn adds isn't there: upcasters don't run, the database checks are skipped, snapshots
don't apply (`WithSnapshots` is ignored, and `TakeSnapshot()` does nothing), nothing is reported, and a long log gets
slow, since grain storage writes the whole log every time. The README says so for grain authors.

## Performance

The [benchmarks](benchmarks.md) measured, on a small virtual machine:

- An activation costs about 2.5 ms, plus a few microseconds per event read: about 10 ms for 1,000 events, and 27 to
  39 ms for 10,000. So [snapshots](#snapshots) are worth turning on for streams of thousands of events, not below.
- One append costs about 0.7 ms however small it is, so a command that raises several events in one `Execute`
  costs much less per event than several commands.
- Upcasting costs a few nanoseconds per step, next to a quarter of a microsecond to deserialize an event.
- The relay's column and index on a journal table cost an append less than the benchmarks can tell apart from noise:
  +0.0 to +3.3 % in the second of #53's runs, and +0.4 % with `pgbench`. The first run's +11.9 % at 100 events a write
  didn't repeat (see [Benchmarks](benchmarks.md#results-relay)). A table that isn't relayed is version 1's.
- The relay reads and checkpoints tens of thousands of events per second with a publisher that costs nothing: about
  63,000 a second at the default `BatchSize` of 100, and about 92,000 at 1,000. A broker, not the relay, sets the pace.

## History

- Epic #2: the design, and the work that built it (#8 to #16), documented it (#17), and released it (#18).
- Version 1 was first released as
  [`10.4.2-rc.1`](https://github.com/escendit/orleans-eventsourcing-cairn/releases/tag/v10.4.2-rc.1), on nuget.org.
- #8 pinned Orleans' conflict behaviour, which the [Conflicts](#conflicts) design depends on.
- [ADR 0001](decisions/0001-allow-the-postgresql-licence.md): the PostgreSQL licence, for Npgsql.
- [ADR 0002](decisions/0002-ship-a-journal-health-check.md): the journal health check.
- [ADR 0003](decisions/0003-expose-the-schema-version-to-the-silo-role.md): the `journals.schema_version` view.
- [ADR 0004](decisions/0004-store-snapshots-as-a-cache-of-state.md) (#46): how snapshots are stored,
  taken, read, and erased.
- [ADR 0005](decisions/0005-name-the-journal-schema-journals.md) (#57): the schema is `journals`, not
  `journal`.
- [ADR 0006](decisions/0006-prefix-the-aggregate-builders-methods-with-with.md) (#59): the builder's
  methods start with `With`.
- [ADR 0007](decisions/0007-relay-the-journal-through-a-strategy.md) (#50): how the relay reads the
  journal, through a strategy per database, starting with PostgreSQL's transaction horizon.
- [ADR 0008](decisions/0008-name-a-health-check-per-relay-and-read-open-transactions-optionally.md)
  (#53): a health check per relay, and the open transactions read only when the relay's role is granted
  `pg_read_all_stats`.
- [ADR 0009](decisions/0009-make-the-relays-schema-opt-in-per-aggregate-type.md) (#53): the relay's
  column and index are opt-in, per aggregate type, with `Create.RelaySource`.
- [ADR 0010](decisions/0010-report-a-relays-lag-until-it-catches-up.md) (#72): a relay's lag is reported on every probe
  until the partition catches up.
- [ADR 0011](decisions/0011-give-the-state-a-typed-envelope.md) (#33): the state folds each event in a typed
  envelope, through a generated `Apply`.
- [ADR 0012](decisions/0012-relay-the-journal-to-nats-jetstream.md) (#68): the relay publishes to NATS JetStream
  through the `Escendit.Orleans.Streaming.Nats` stream provider, in a sixth package.
- #31: an organization can be erased from some aggregate types only.
- Epic #45: version 2, with snapshots and the relay, documented (#54) and released (#55).
- Version 2 was first released as
  [`10.4.2-rc.2`](https://github.com/escendit/orleans-eventsourcing-cairn/releases/tag/v10.4.2-rc.2), on nuget.org.
