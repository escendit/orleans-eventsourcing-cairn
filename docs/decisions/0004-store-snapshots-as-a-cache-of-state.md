# 0004. Store snapshots as a cache of state

- Status: Accepted
- Date: 2026-12-23
- Issue: #46

## Context

Every activation reads its aggregate's whole stream. The [benchmarks](../benchmarks.md) show about 2.5 ms plus a few
microseconds per event: 10 ms for 1,000 events, and 27 to 39 ms for 10,000. Version 2 (#45) adds snapshots: the
aggregate's `TState` at a version, so that `ReadStateFromStorage` reads the latest snapshot and then only the events
after it.

The constraints from version 1 hold:

- **The journal is the source of truth.** Stored events are never rewritten. Deleting every snapshot must leave the
  journal correct, and only make activations slower.
- **Least privilege.** The silo's role has `SELECT` and `INSERT` on its journal tables, and nothing that could change
  them ([Security → Rules for agents](../agents/security.md#rules-for-agents)). The startup validation warns about
  more.
- **One table per aggregate type**, catalogued in `journal.aggregates`, whose names must fit PostgreSQL's 63-byte
  limit with their constraint names. A journal table name is at most 49 bytes.
- **Provider parity.** The same grain code runs under `CustomStorage` and `LogStorage`.
- **A command never fails for something that didn't decide it.** Orleans retries a failed `ReadStateFromStorage`
  without end, so a read must not throw for a problem it can recover from.

`TState` is the grain author's class, folded by `Apply`, and it changes between releases in two ways: its shape (a
property renamed, added, or removed), and its meaning (`Apply` folds an event differently, such as after a bug fix).
Either one makes a snapshot written by the older release wrong for the newer one, and only the second can't be seen
in the JSON.

## Decision

### Where they're stored

Each aggregate type gets a snapshot table with **the same name as its journal table, in a schema of its own,
`snapshots`**: `sales.order` has `journals.sales_order` and `snapshots.sales_order`. The catalog doesn't change:
every catalogued aggregate type has both tables, whether its grain uses snapshots or not. The schema name has no `_`,
and isn't configurable. It's plural, like `journals` and the catalog `aggregates`, and `snapshots` isn't a PostgreSQL
keyword at all, while `snapshot` is one.

The journal schema is `journal` in version 1; #57 renames it `journals` before the first full release, and this ADR
uses the new name.

| Column | Type | Notes |
| --- | --- | --- |
| `organization` | `text` | The primary key is `(organization, aggregate_id)`: one snapshot per stream. |
| `aggregate_id` | `text` | |
| `version` | `integer` | The aggregate's version the state is at. |
| `event_id` | `uuid` | The `id` of the stored event at `version`, copied from the journal row when the snapshot is written. |
| `state_version` | `integer` | The state's version, from the grain's registration. See [How a snapshot goes stale](#how-a-snapshot-goes-stale). |
| `state_hash` | `text` | A hash of the state's JSON contract, computed by Cairn. See [How a snapshot goes stale](#how-a-snapshot-goes-stale). |
| `data` | `json` | The state's JSON. |
| `recorded_at` | `timestamptz` | `DEFAULT now()`, set again when the row is replaced. |

The constraints are `<table>_pkey`, and one check `<table>_version_check`, `CHECK (version > 0 AND state_version >
0)`. There's no foreign key to the journal table.

- A Cairn migration creates the schema, and a snapshot table for every aggregate type already in the catalog, and
  grants it to the roles that already have `INSERT` on the journal table (as
  [ADR 0003](0003-expose-the-schema-version-to-the-silo-role.md) did for the view).
- `Create.JournalTable` creates both tables, and `Delete.JournalTable` deletes both.
- The table-name rules don't change: the same name, in another schema, has the same constraint names, and no
  aggregate type's journal table can take a snapshot table's name.

### Writing

A snapshot is the grain's **confirmed** state at its **confirmed** version, Orleans' `ConfirmedState` and
`ConfirmedVersion`, which always belong together. Never `State`: in a reentrant grain, `State` can already hold
another call's events that aren't stored yet.

It's written with one statement, an upsert that takes `event_id` from the journal row at that version:

```sql
INSERT INTO snapshots."sales_order" AS snapshot
    (organization, aggregate_id, version, event_id, state_version, state_hash, data)
SELECT journal_event.organization, journal_event.aggregate_id, journal_event.version, journal_event.id,
       @state_version, @state_hash, @data
FROM journals."sales_order" AS journal_event
WHERE journal_event.organization = @organization
  AND journal_event.aggregate_id = @aggregate_id
  AND journal_event.version = @version
ON CONFLICT (organization, aggregate_id) DO UPDATE
SET version = excluded.version, event_id = excluded.event_id, state_version = excluded.state_version,
    state_hash = excluded.state_hash, data = excluded.data, recorded_at = now()
WHERE excluded.state_version <> snapshot.state_version
   OR excluded.state_hash <> snapshot.state_hash
   OR excluded.version > snapshot.version;
```

- The grain doesn't need to know the event's id, which Orleans doesn't hand back under `CustomStorage`.
- If the event at that version isn't stored, nothing is written.
- A later snapshot replaces an earlier one, an older one never replaces a later one of the same state, and a snapshot
  of the running build's state replaces one of any other.
- The silo's role already has `SELECT` on the journal table, so this needs no new right there.

### When one is taken

Snapshots are **opt-in per aggregate type, off by default**, with the aggregate's registration:

```csharp
services.AddJournalAggregate<OrderGrain>(aggregate => aggregate
    .WithEvent(
        OrderJsonContext.Default.OrderPlaced,
        "com.example.sales.order.placed.v1",
        "https://example.com/schemas/sales/order/placed/v1.json")
    .WithSnapshots(OrderJsonContext.Default.OrderState, stateVersion: 1));
```

The builder's methods start with `With`, so each call reads as adding a feature to the aggregate: #59 renames today's
`Event` and `Upcast` to `WithEvent` and `WithUpcaster`.

`every` is an optional number of events, at least 1, and **1,000 by default**: `.WithSnapshots(..., every: 500)` sets
another. The grain takes a snapshot, itself, when its activation is at least `every` events past the version of the
snapshot it last read or wrote (0 without one):

- **after a command**, in `Execute`, once the conditional raise is confirmed; and
- **after a read**, in `ReadStateFromStorage`, once the state is folded. This is how a stale or missing snapshot is
  replaced: the full replay that follows it reads at least `every` events, if the stream has them.

The state is serialized at once, on the grain's scheduler, before anything else can change it, and then written:

- **After a command, the write is awaited**, so the command's work ends with the call.
- **After a read, the write runs in the background**, off the grain's scheduler, and the activation doesn't wait for
  it. A read that has just replayed many events is the slow path already; the snapshot that heals it shouldn't add to
  it. The write only moves the row forward, and only if the event is stored, so it's safe to finish after the call,
  or after the activation is gone.

Background writes go through **one bounded queue per silo**, drained by a few writers, so the database sees a steady
trickle, never a burst:

- **When the queue is full, the write is dropped**: logged and counted, with the aggregate type only. The stream's
  next read queues it again, so nothing is lost but a replay. This matters most after a release that changes
  `TState` (see [How a snapshot goes stale](#how-a-snapshot-goes-stale)), when every stream's first activation
  replays and wants to write at once.
- **When the silo stops**, it waits a short, fixed time for the queue to drain, and then drops what's left. A
  snapshot is a cache: one that's lost costs a replay, while a shutdown that waits on the database costs every grain
  on the silo.

The queue's capacity, its writers, and the drain time are options, with defaults #48 sets and #49 measures.

Either way, **a failed snapshot write never fails the command or the read**: it's logged (with the aggregate type
only, as all of Cairn's telemetry), and the next chance tries again. The events are already stored by then, so
nothing is lost. The snapshot write is never in the append's transaction, and the append path doesn't change.

### On the grain's request

A grain can also ask for a snapshot, such as after a command that closes the aggregate, or before a known quiet
period, with a protected method on `JournaledAggregate`:

```csharp
await Execute(state => [new OrderClosed()]);
await TakeSnapshot();
```

`TakeSnapshot()` writes the confirmed state now, if it's past the last snapshot's version, as an awaited write after a
command does, and counts as the last snapshot for `every`. It never throws for a failed write. Where snapshots don't
apply, it completes and does nothing: when the aggregate type doesn't use them, and under `LogStorage`. So grain code
that calls it runs the same under both providers.

Not by time, and not on deactivation. A time needs a timer per activation and says nothing about how much a read
would cost. A snapshot on deactivation slows every shutdown, never runs when a silo fails, and covers nothing that
`every` doesn't.

### Reading

With snapshots on, `ReadStateFromStorage` asks the store for the stream's snapshot **with the build's state version
and state hash, whose `event_id` is the `id` of the stream's stored event at its `version`**, and for the events
after that version.
The check against the journal row is one primary-key lookup, and it means a snapshot is only used if the event it was
taken at is still stored. The events after the version are read as today, with the same gap check, starting at
`version + 1`. The version returned to Orleans is the snapshot's version plus the events read after it.

A snapshot is **ignored, never upcast or repaired**, and the stream replayed from version 1, when:

- there's none, or its `state_version` or `state_hash` isn't the build's;
- its `event_id` doesn't match, or there's no event at its `version`;
- its `data` can't be deserialized into `TState`;
- **reading it fails**, such as a timeout or a right that's gone. The snapshot is read with its own statement, so the
  journal read can go on without it.

Each of the last two is logged as a warning, with the aggregate type only. If the journal read fails too, the read
throws, as it does today, and Orleans retries it.

**The activation then heals itself**, from the replay that served the request, with no second one:

1. The request is served from the full replay, on the grain's scheduler, as without snapshots.
2. The replayed state is serialized there, at once, before the grain takes its next call: `TState` is mutable, and a
   later call would change it under a writer on another thread. The JSON is the copy.
3. The corrective snapshot is written in the background, off the grain's scheduler. The request never waits for it,
   and never sees it fail; a failed write is logged, and the next read or command tries again.

### How a snapshot goes stale

Two things mark the state a snapshot was written in, and a snapshot is only read if both match the build's.

- **`state_hash`, computed by Cairn**: a SHA-256 of the state's JSON contract, built when the silo starts from the
  `JsonTypeInfo<TState>` and every type it reaches. The contract is each property's JSON name and type, element,
  key, and value types, and polymorphic types with their discriminators, in a fixed order. So a property renamed,
  added, removed, or retyped changes it, and **nobody has to remember to**. A change that leaves the JSON the same
  (a C# rename with the same JSON name, a new method) doesn't. A new System.Text.Json that describes the same JSON
  differently only costs one replay per stream.
- **`stateVersion`, from the registration**: an integer from 1 that the grain author raises when **what `Apply` makes
  of an event** changes, such as after a bug fix, which no hash of the JSON can see, and when **a custom
  `JsonConverter`** in the state writes different JSON. The metadata names a type with its own converter only by the
  converter's type, so the hash can't see inside it; the README says so. Adding an event type, a new
  major, or an upcaster doesn't change it: upcasters never change what an old event means (see
  [Events, majors, and upcasters](../design.md#events-majors-and-upcasters)).

### Serialization

The state is serialized with System.Text.Json and source generation, like events: the `JsonTypeInfo<TState>` passed
to `WithSnapshots`. The startup validation checks it's for the grain's `TState`. It's stored in a `json` column, as the
bytes the serializer wrote, like `data` in the journal.

`TState` must round-trip through its JSON: applying the same events to a state and to its deserialized copy gives the
same state. The README says so, with an example test. Cairn can't check it.

### Organization and erasure

The organization is the first column of the key, and every snapshot query filters by it, like the journal's.
`IJournalEraser.EraseOrganizationAsync` deletes the organization's snapshots from every catalogued snapshot table in
the same transaction as its events; the number it returns is still the number of events. The overload of #31 does
the same for the aggregate types it erases. The eraser's role needs `DELETE` and `SELECT` on the snapshot tables too;
without them, the erasure fails and deletes nothing.

### Rights

| Role | On `snapshots.<table>` | On the schema |
| --- | --- | --- |
| The silo's role | `SELECT`, `INSERT`, `UPDATE` | `USAGE` on `snapshots` |
| The eraser's role | `SELECT`, `DELETE` | `USAGE` on `snapshots` |

`Create.JournalTable(type, role)` grants the silo's. The silo never needs `DELETE` on a snapshot table, and still
never needs more than `SELECT` and `INSERT` on a journal table. For an aggregate type with snapshots on, the startup
validation checks the snapshot table, its columns, and the silo's three rights, and **stops the silo if one is
missing**, as it does for the journal table. A snapshot is a cache, so the silo could run without it, but only slowly,
which nobody would notice until it matters. `PrivilegeCheck` covers `DELETE`, `TRUNCATE`, and ownership of the
snapshot table.

### Under `LogStorage`

Snapshots don't apply: Orleans keeps the log in grain storage and never calls `ReadStateFromStorage`. The
`WithSnapshots` registration is accepted and ignored, and `TakeSnapshot()` does nothing, so the grain's code and
registration don't change between providers. The README
adds it to [What differs under `LogStorage`](../../README.md#what-differs-under-logstorage).

## Alternatives

- **A snapshot table next to the journal table, `journals.sales_order_snapshot`.** Rejected: the suffix pushes the
  check constraint's name past 63 bytes, so every table name would have to get shorter (a migration, and aggregate
  types that worked in version 1 rejected); `sales.order.snapshot`'s journal table would take `sales.order`'s snapshot
  table's name; and the silo would hold `UPDATE` in the journal schema, which the privilege check would have to tell
  apart from `UPDATE` on a journal table.
- **The singular, `snapshot`.** Rejected: `SNAPSHOT` is a PostgreSQL keyword (`SET TRANSACTION SNAPSHOT`). It's
  non-reserved, so it works unquoted today, but a keyword is the name a later PostgreSQL release may reserve, and it
  reads ambiguously in SQL.
- **A prefixed schema, such as `journal_snapshot`.** Rejected: it would make a clash with an application's own
  schema less likely, but Cairn's schema names are single words, like `journals`, and a configurable name is a
  decision of its own, for both schemas.
- **One shared snapshot table, with an `aggregate_type` column.** Rejected for the reasons the journal has a table
  per type (see [A table per aggregate type](../design.md#a-table-per-aggregate-type)): every index holds every type's
  rows, and rights can't be granted per type.
- **Keep every snapshot (insert only), and read the latest.** Rejected: the silo would need no `UPDATE`, but the table
  grows without end, and someone with `DELETE` would have to prune it.
- **One snapshot per stream and state version, `(organization, aggregate_id, state_version)`.** Rejected: each release
  that raises the state version leaves a dead row per stream behind. One row per stream lets a rolling deployment's
  old and new silos replace each other's snapshot until it ends, which only costs replays.
- **Only a state version, set by hand.** Rejected: a shape change is the common one, and the easiest to forget;
  the hash catches it for free.
- **Only a hash of the state's JSON contract.** Rejected: it misses a change in what `Apply` does, which no JSON
  shows.
- **Upcast a stale snapshot.** Rejected: an upcaster for every state version would be code to write and test for
  something a replay recovers by itself.
- **Write every snapshot in the background**, after commands too. Rejected: a command's write costs one statement in
  every `every` commands, so awaiting it is cheap, and keeps a command's work inside its call. Only the read's write,
  which heals a slow activation, is worth moving off it.
- **An unbounded queue, or none, for background writes.** Rejected: after a release that changes `TState`, every
  activation would write at once, against a database that's already serving their replays.
- **Wait for every queued write when the silo stops.** Rejected: it ties the shutdown to the database for a cache.
- **Awaiting the read's write too.** Rejected: it adds a write to an activation that has just replayed at least
  `every` events, the slowest path there is.
- **Throw when the snapshot can't be read**, as a journal read does. Rejected: the journal alone can answer the read,
  and the startup validation already stops a silo that's misconfigured.
- **Write the snapshot in the append's transaction.** Rejected: it slows every append, and a failed snapshot would
  fail the command.
- **`jsonb`.** Rejected: it reorders keys, and System.Text.Json, by default, reads a polymorphic `$type` only as the
  first property, so a state with a polymorphic property could stop deserializing. Cairn never queries inside
  `data`.
- **A foreign key to the journal row**, instead of the `event_id` check. Rejected: it ties the eraser's and
  `Delete.JournalTable`'s order to it across two schemas, and the check on read already guarantees the same, at the
  cost of one index lookup.
- **No manual request**, so only `every` decides. Rejected: the grain knows moments `every` can't, such as an
  aggregate that's just been closed. The request stays a no-op where snapshots don't apply, so provider parity holds.
- **No default for `every`**, so each aggregate type chooses. Rejected: most would copy the same number, and a
  default that follows from the benchmarks is a better starting point than a guess. **A lower default, such as
  500**, saves about 2 ms on an average activation, for twice the snapshot writes; below a few hundred events, the
  fixed 2.5 ms of an activation dominates anyway.
- **On for every aggregate type.** Rejected: a version 1 grain would change behaviour on upgrade, and its `TState`
  may not round-trip through JSON.

## Consequences

- An aggregate with snapshots on activates in about the time of reading its snapshot and fewer than `every` events,
  plus one primary-key lookup, whatever its stream's length. #49 measures it.
- **Why 1,000 by default.** On the [benchmark machine](../benchmarks.md), an activation costs about 2.5 ms plus about
  7.5 µs per event: 10 ms for 1,000 events. With `every` at 1,000, no activation reads more than 1,000 events past its
  snapshot, so none is slower than a 1,000-event stream is today (about 6 ms on average, before the snapshot's own
  read). A snapshot write costs about what an append does, 0.7 ms, which is under a microsecond per event at 1,000,
  and a stream of fewer than 1,000 events never writes one. These numbers leave out the snapshot's read, which
  grows with the state; #49 measures it, and the default may change with its results before the release.
- Turning snapshots on or off is a code change, with no migration. A snapshot table of an aggregate type with
  snapshots off stays empty, or keeps rows that are no longer read, until the organization is erased.
- Grain authors take on two obligations: `TState` round-trips through its JSON, and `stateVersion` goes up when what
  `Apply` does changes. A shape change needs nothing from them. Forgetting the second gives a wrong state, silently,
  until the stream's next replay; the fix is to raise it in the next release. The README says so where it explains
  `WithSnapshots`.
- The hash of the state's contract is computed once per aggregate type when the silo starts, from metadata the source
  generator already wrote.
- **A release that changes `TState` invalidates every snapshot of that aggregate type at once.** Until each stream is
  read again, its activations are as slow as in version 1, and the queue of background writes is at its fullest. The
  README tells operators to expect it.
- **A large state costs more to write**, on every snapshot. PostgreSQL already compresses a large `json` value
  (TOAST), so Cairn neither compresses the state nor limits its size; `every` is the knob.
- A background write can finish after its activation is gone, so the tests of #48 wait for it explicitly, never on
  a delay.
- Cairn takes a second schema name in the application's database, and a common word. Cairn's migration that creates
  `snapshots` fails if the schema already exists, rather than sharing it with tables Cairn doesn't own, and the upgrade
  stops there until the name is free.
- The snapshot tables hold an organization's data, derived from its events, and are erased with it.
- A new interface in the core package, `IJournalSnapshotStore`, beside `IJournalStore`, reads and writes snapshots,
  so the stores that implement `IJournalStore` today don't break. The PostgreSQL store implements both.
  `JournaledAggregate` gets one protected method, `TakeSnapshot()`.
- What changes with the work that follows (#47 to #49, and #54):
  - the schema: a `snapshots` schema, a migration, `Create.JournalTable` and `Delete.JournalTable`, and the schema
    version the startup validation needs;
  - [Schema migrations](../agents/schema-migrations.md), [Security](../agents/security.md#rules-for-agents), and
    [Orleans](../agents/orleans.md): the snapshot tables, the silo's `UPDATE` on them, and the snapshot path of
    `ReadStateFromStorage` and `Execute`;
  - [`docs/design.md`](../design.md): the roles table, the startup checks, and a section on snapshots;
  - the README: `WithSnapshots`, the eraser's grants, and `LogStorage`.
