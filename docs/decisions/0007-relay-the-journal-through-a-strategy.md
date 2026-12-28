# 0007. Relay the journal through a strategy, starting with the transaction horizon

- Status: Accepted, partly superseded by [0009](0009-make-the-relays-schema-opt-in-per-aggregate-type.md), amended by
  [0012](0012-relay-the-journal-to-nats-jetstream.md)
- Date: 2026-12-23
- Issue: #50

## Context

Version 2 (#45) adds a relay: it publishes stored events to a broker, at least once. The design always meant it to
read the journal in `position` order, but `position` alone isn't safe (see
[Keys and ordering](../design.md#keys-and-ordering)). `journals.position` is a sequence, which hands out its numbers
when a row is inserted, not when its transaction commits. Two appends can commit in the other order, so a reader that
checkpoints "everything up to 1,042" skips the event numbered 1,041 that commits a moment later. And it skips it
forever.

The constraints from versions 1 and 2 hold:

- **Rows are never rewritten**, and the journal is the source of truth.
- **Least privilege.** The silo's role has `SELECT` and `INSERT` on its journal tables. The relay gets a role of its
  own, never the silo's or the eraser's.
- **Every table and right comes from migrations**, and is checked before anything runs on it.
- **The append path** is the hot path. Every silo pays for whatever the relay adds to it, whether a relay runs or
  not. One append costs about 0.7 ms ([benchmarks](../benchmarks.md#append-throughput)).
- **One table per aggregate type**, catalogued in `journals.aggregates`. Names fit PostgreSQL's 63-byte limit with
  their constraints: a table name is at most 49 bytes.
- **Every package shares the Orleans version**, and telemetry carries the aggregate type only.

PostgreSQL is Cairn's only database, but the journal store is an interface (`IJournalStore`), and another database may
come. The ways to read committed events in order differ between databases more than the ways to append do. Within one
database there are several ways, too.

## Decision

### Packages

The relay is split the way the journal is (`Cairn` and `Cairn.PostgreSQL`): one package that knows no database, and
one per database.

| Package | Holds | Depends on |
| --- | --- | --- |
| `Escendit.Orleans.EventSourcing.Cairn.Relay` | The relay loop, a `BackgroundService` on any generic host; `RelayedEvent`; `IJournalEventPublisher`; the Orleans Streams publisher; the strategy abstraction; the options, telemetry, and the `cairn-relay` health check; `AddCairnRelay`. | The hosting abstractions and Orleans' streaming abstractions. No database, and not the core `Cairn` package: the relay never upcasts. |
| `Escendit.Orleans.EventSourcing.Cairn.Relay.PostgreSQL` | The transaction horizon strategy, its checkpoints and leases, and its startup checks; `UsePostgreSql`. It shares the code in `src/Orleans/Shared/PostgreSQL` with the other PostgreSQL packages. | `Cairn.Relay`, Npgsql. |
| `Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Migrations` | Also the relay's migration, and `Create.RelayAccess` and `Delete.RelayAccess`. | Unchanged. |

That makes five packages. A relay never pulls in the silo's store, and the silo's store never carries relay code.

### Providers and strategies

A relay is configured with one **provider**, the database, and one **strategy** within it: how that database hands
over its committed events in order.

| Level | What it owns | Examples |
| --- | --- | --- |
| Provider: a package, such as `Cairn.Relay.PostgreSQL` | The connection (an `NpgsqlDataSource` from dependency injection, never the silo's), the catalog, the `relays` schema, the lock it elects with, and the code its strategies share. | PostgreSQL; later, perhaps SQL Server. |
| Strategy: a class in its provider's package | Reading, acknowledging, claiming a part of the journal, and its own startup checks and rights, which differ by strategy. | PostgreSQL: the transaction horizon (this ADR), logical replication, an outbox. SQL Server: a `rowversion` horizon, change data capture, an outbox. |

```csharp
services.AddCairnRelay("orders-to-streams", relay => relay
    .WithPublisher<OrleansStreamJournalEventPublisher>()
    .UsePostgreSql("relay-db", postgres => postgres
        .UseTransactionHorizon()));
```

Each relay has a name, and exactly one provider and one strategy, checked when it starts. Two relays, such as two
brokers, run side by side with their own progress.

The loop only knows the strategy. A provider is a package and a registration method, not an interface: what its
strategies share is code inside it. The names below are sketches; #52 names them for real.

```csharp
public interface IJournalRelayStrategy
{
    RelayOrdering Ordering { get; }

    // The parts of the journal that relay independently: aggregate types, or the whole journal.
    Task<IReadOnlyList<RelayPartition>> GetPartitionsAsync(string relay, CancellationToken cancellationToken);

    // Null when another instance holds the partition.
    Task<IRelayClaim?> TryClaimAsync(string relay, RelayPartition partition, CancellationToken cancellationToken);

    Task<IReadOnlyList<JournalValidationFinding>> ValidateAsync(string relay, CancellationToken cancellationToken);
}

public interface IRelayClaim : IAsyncDisposable
{
    // Cancelled when the claim is lost.
    CancellationToken Lost { get; }

    // From the last acknowledged position: polled, or pushed by the database. A batch is never empty.
    IAsyncEnumerable<RelayBatch> ReadAsync(CancellationToken cancellationToken);

    // Only after the batch is published, in order: saves a checkpoint, deletes outbox rows, or confirms an LSN.
    Task AcknowledgeAsync(RelayBatch batch, CancellationToken cancellationToken);
}

// The position is opaque to the loop: only its strategy reads it.
public sealed record RelayBatch(IReadOnlyList<RelayedEvent> Events, RelayPosition Position);
```

The loop claims the partitions it can, reads each one's batches, publishes them, and acknowledges each after it's
published. A failed publish is retried with backoff and never acknowledged.

**Every strategy must:**

- yield only committed events, and never one behind a position it has acknowledged;
- keep each stream in version order;
- move only forward when it acknowledges;
- let at most one instance hold a partition, apart from a short overlap when a connection is lost;
- build each `RelayedEvent` from the stored row, as stored.

A test suite in the integration tests holds every strategy to it, starting with this one. The loop's own tests run
against fakes of both shapes, a polled one and a pushed one.

**`RelayOrdering`** is what a strategy guarantees beyond order per stream:

| Value | Guarantee | Such as |
| --- | --- | --- |
| `PerStream` | Each stream's version order, and nothing more. | An outbox read in shards. |
| `PerPartition` | One stable order within each partition. | The transaction horizon, per aggregate type. |
| `CommitOrder` | Commit order across the whole journal. | Logical replication. |

The test suite checks each strategy against what it declares. A relay can require a minimum
(`RequireOrdering(RelayOrdering.CommitOrder)`, for consumers that join across aggregate types). A strategy that
declares less stops the relay at startup, instead of quietly giving a weaker order. The loop behaves the same whatever
the value.

A strategy that changes the schema, the rights, or the append path needs an ADR of its own. An outbox would write in
the append's transaction, after its guarded inserts so that the transaction horizon keeps its order (see
[Why each stream stays in order](#the-transaction-horizon)), and logical replication needs the `REPLICATION` right and
a slot. Both strategies fit the abstraction above, and neither is part of version 2.

### The transaction horizon

The only strategy in version 2. Each journal table gets a column, and an index on it:

```sql
ALTER TABLE journals."sales_order"
    ADD COLUMN transaction_id xid8 NOT NULL DEFAULT pg_current_xact_id();
CREATE INDEX "sales_order_relay_idx" ON journals."sales_order" (transaction_id, position);
```

`pg_current_xact_id()` is the id of the transaction that inserts the row. The silo never writes it or reads it, and
its role and its startup checks don't change. A relay reads one aggregate type, in one statement:

```sql
SELECT ...
FROM journals."sales_order"
WHERE (transaction_id, position) > (@checkpoint_transaction_id, @checkpoint_position)
  AND transaction_id < pg_snapshot_xmin(pg_current_snapshot())
ORDER BY transaction_id, position
LIMIT @batch_size;
```

**Why it never skips.** `pg_snapshot_xmin` is the oldest transaction still running when the statement starts, and
the statement's rows and its snapshot are the same snapshot. Every transaction below it has finished: committed and
visible, or rolled back. Every transaction that commits later has an id at least that high, so it sorts after any
checkpoint the relay has taken.

**Why each stream stays in order.** An append inserts version N + 1 only once version N is committed and visible: the
insert's guard reads it (see [Keys and ordering](../design.md#keys-and-ordering)). Version N's transaction got its id
before that commit, and N + 1's gets one after it, so N's id is lower. One append is one transaction, and its events
are in `position` order within it.

That holds only while **an append's first write is its first guarded insert**. A transaction takes its id at its
first write, and that insert's guard has just seen version N committed. A transaction that writes anything earlier,
such as an outbox row, takes its id before it reads version N, and can sort before it: a stream would then be relayed
out of order. The append path keeps this rule, and #52's contract tests check it with appends that race on one
stream.

So the order is `PerPartition`: one total order within each aggregate type, which keeps every stream's version order,
but isn't commit order. Across aggregate types there's no order.

**Existing rows.** `pg_current_xact_id()` is `STABLE`, so the column is added with a fast default, without rewriting
the table. Each v1 row reads as the migration's own transaction id, which sorts below every later append, and the v1
rows stay in `position` order. This was checked on PostgreSQL 18.7 (the image the integration tests pin); #52 tests it
on the migration.

**Two migrations, so appends never wait for the index.** Building an index on a table that already holds events
blocks the table's inserts until it's done. The migrations only add a column and an index, and never touch an event,
so Cairn's change comes in two steps:

1. **A migration in a transaction**, like every other: the column on every catalogued table, the `relays` schema,
   and `relays.checkpoints`. Adding the column only changes the catalog, but it takes each table's exclusive lock for
   that moment, so the migration sets a `lock_timeout` and fails rather than queue behind a long transaction.
2. **A migration outside a transaction** (`TransactionBehavior.None`): `CREATE INDEX CONCURRENTLY` on every catalogued
   table, one statement each. Appends go on while it builds. PostgreSQL allows neither a transaction nor a `DO`
   block around it, so the migration reads the catalog itself and runs one statement per table. A concurrent build
   that fails leaves an invalid index behind, which `IF NOT EXISTS` would then skip, so each table's step first drops
   the index if it's invalid, then builds it. Running the migration again after a failure finishes what's left.

The schema version the relay needs is the second one's. `Create.JournalTable` creates an empty table, so it builds the
index the ordinary way, in the application's migration. The relay's startup checks report an index that's missing
or invalid, for each aggregate type; without it, the relay would still be correct, but would read a whole table for
every batch.

**Lag.** The horizon waits for the oldest transaction that holds an id in the **whole server**, not only in the
journal: a long migration, a forgotten open transaction, a prepared transaction, another database on the same server.
Nothing is skipped; it's only late. The relay measures how far behind it is and why (see
[Telemetry and health](#telemetry-and-health)), and the README tells operators what holds it back.

- The relay never holds a transaction id itself. Its leases are session locks, not row locks, and its checkpoint
  writes are short.
- It reads from the primary, where it also writes its checkpoints.
- It polls, backing off while there's nothing to read, up to a cap. A `NOTIFY` in the append's transaction would wake
  it sooner, but PostgreSQL serializes the commits of every transaction that notifies.

### Checkpoints

The transaction horizon keeps its progress in a schema of its own, `relays`, created by Cairn's migration, which
fails if the schema already exists:

| Column | Type | Notes |
| --- | --- | --- |
| `relay` | `text` | The relay's name. The primary key is `(relay, aggregate_type)`. |
| `aggregate_type` | `text` | |
| `transaction_id` | `xid8` | The last published event's. |
| `position` | `bigint` | |
| `updated_at` | `timestamptz` | `DEFAULT now()`, set again on every write. |

- **Per relay and aggregate type.** Each aggregate type is read from its own table and index, can be granted on its
  own, and can be relayed by another instance. Per organization would mean a checkpoint and a lease for every tenant.
  One for the whole journal would mean reading every table in one merged order, which buys no guarantee a consumer
  needs from this strategy.
- **A checkpoint moves only after a publish succeeds**, in a short statement of its own.
- A new catalogued aggregate type is found when the relay next reads the catalog, and starts from its first event.

### Election

Each relay instance tries to claim each partition. Under the transaction horizon, a claim is a session advisory lock,
`pg_try_advisory_lock`, keyed by Cairn and a hash of the relay's name and the aggregate type, held on a connection of
its own. If the connection is lost, so is the claim, and that partition stops publishing until the claim is won again.
Several instances share the aggregate types between them.

A session lock needs a session: a pooler that hands out connections per transaction (such as PgBouncer in transaction
mode) breaks it, and the README says so.

### Ordering and delivery

**At least once**, in order per stream. The CloudEvent `id`, a UUIDv7, is what a consumer deduplicates on. While a
lost claim changes hands, two instances may publish the same events, so a consumer can see one twice, or a stream's
events briefly out of order; it orders them by `aggregateversion`.

```csharp
public interface IJournalEventPublisher
{
    // Completes once the broker has every event, or throws; never in part.
    Task PublishAsync(string aggregateType, IReadOnlyList<RelayedEvent> events, CancellationToken cancellationToken);
}
```

A failed publish is retried, the whole batch, with exponential backoff up to a cap, and the position doesn't move.
There's no dead-letter queue: an event that can never be published stops its partition. That's the price of never
skipping one. It's logged, counted, and visible as lag. An application that wants a dead-letter queue builds it into
its publisher.

**The Orleans Streams publisher** ships in `Cairn.Relay`. It publishes each event to the stream provider named in its
options, on the stream `StreamId.Create(aggregateType, "<organization>/<aggregate id>")`, so each aggregate's events
go to one Orleans stream, in order. Its delivery is the stream provider's: a persistent provider has the event once
`OnNextAsync` completes, while memory streams lose what's in flight when a silo stops, which the README says. It needs
a cluster client or a silo in the relay's host.

### The format on the wire

A `RelayedEvent` is a CloudEvent built from the stored row, **as stored, and never upcast**:

- every stored attribute, with `type`, `dataschema`, and `datacontenttype` as written;
- `data` as the stored bytes;
- `specversion` `1.0`, and `subject`, the aggregate id;
- the extensions `organization`, `aggregatetype`, and `aggregateversion`.

The bytes are the evidence (see [Rows are CloudEvents](../design.md#rows-are-cloudevents)), a consumer reads the major
from `type`, and upcasting would bring every grain's event registry into the relay. A consumer can run the same
upcasters itself. `RelayedEvent` is Cairn's own record, serializable by Orleans, with no dependency on a CloudEvents
SDK.

### Where it runs

The relay is a `BackgroundService`, on any generic host: in its own process, or beside a silo. It doesn't need the
Orleans runtime, apart from the Orleans Streams publisher. Not a grain or a grain service: Orleans can briefly run two
activations of a grain (see [Conflicts](../design.md#conflicts)), and the relay would run as the silo's role.

### Rights

| Object | The relay's role |
| --- | --- |
| Each journal table | `SELECT` |
| `journals.aggregates`, `journals.schema_version` | `SELECT` |
| `relays.checkpoints` | `SELECT`, `INSERT`, `UPDATE` |
| The `journals` and `relays` schemas | `USAGE` |

It's never the silo's role or the eraser's, and it can't change or delete an event.

The application grants it with a helper of its own, apart from the journal's, in its migrations:

```csharp
Create.RelayAccess("cairn_relay");                 // the catalog, the checkpoints, and every catalogued table
Create.RelayAccess("cairn_relay", "sales.order");  // or the listed aggregate types only
```

- Each grant can run again. An application that adds an aggregate type calls it again in the same migration as
  `Create.JournalTable`, which grants nothing to the relay. The README shows them together.
- An aggregate type that isn't catalogued throws, and grants nothing. The role can't be `public`.
- `Delete.RelayAccess` revokes the same, for `Down()`.

When the relay starts, its strategy checks every table it will read, the columns, the checkpoint table, the rights,
and the schema version, and the relay doesn't publish anything while one is missing. An index that's missing or
invalid is a warning, since the relay is only slower without it. Each finding names the aggregate type and
what's missing, as the silo's checks do. More than it needs, such as `INSERT` on a journal table, is reported like the
silo's `PrivilegeCheck`.

### Erasure

The eraser deletes an organization's rows, and its role gains nothing. An event that's erased before it's published
is never published. An event that's already published is outside the journal: the broker's retention, and whatever
consumers store, are the application's to erase. The README says so. Checkpoints don't change.

### Telemetry and health

The relay reports through Cairn's `ActivitySource` and `Meter`, with the relay's name and the aggregate type only:
publishes, batch sizes, retries, and **lag**, the time between an event's `recorded_at` and its publish. A strategy
can add its own measure; the transaction horizon reports the age of the oldest transaction holding it back. The
health check `cairn-relay` reports failed startup checks, and lag above a threshold set in the options.

### The append path

The column and its index cost one more index entry per event on every table, whether a relay runs or not.
`StoreAppendBenchmarks` may be **at most 10% slower** than in version 1 at every batch size: at most 783 µs for one
event (712 µs today), 2,255 µs for 10 (2,050 µs), and 15,819 µs for 100 (14,381 µs), on the same machine.
`GrainAppendBenchmarks` is measured with it. #53 measures both, before and after, and records them in the
[benchmarks](../benchmarks.md). It isn't done while it's over: the cost comes down, the relay's schema becomes
opt-in, or a new ADR raises the budget.

## Alternatives

- **An outbox table, written in the append's transaction.** Rejected for version 2: every event is written twice, the
  silo needs `INSERT` on a new table, and the relay `DELETE` on it. It fits the strategy abstraction, if an
  application needs it later.
- **Logical replication.** Rejected for version 2: it gives commit order across the journal, at no cost to the append,
  but it needs `wal_level = logical`, which many managed databases don't allow to be changed, and the `REPLICATION`
  right, which is server-wide. A slot whose relay is down keeps WAL until the disk fills. It fits the strategy
  abstraction too.
- **Checkpoint on `position`, and wait for a gap to fill or time out.** Rejected: a long transaction outlasts any
  timeout, and an event behind it is skipped forever.
- **Serialize appends with a lock, so `position` follows commit order.** Rejected: every append in the journal would
  wait for every other.
- **`LISTEN`/`NOTIFY` to wake the relay.** Rejected: a notifying commit takes a lock that serializes every other
  notifying commit.
- **One relay package, with PostgreSQL inside.** Rejected: it ties the relay to one database, where the journal's store
  is an interface.
- **The PostgreSQL relay inside `Cairn.PostgreSQL`.** Rejected: it keeps four packages, but the silo's store would
  carry relay code, and depend on the relay.
- **A provider interface that hands out strategies.** Rejected: the loop never needs it. What a provider's strategies
  share is code, which a package already holds.
- **A checkpoint interface and a lease interface, beside a source that only reads.** Rejected: an outbox has no
  checkpoint, and a replication slot is its own lease. Both belong to the strategy.
- **Checkpoints per organization, or one for the whole journal.** Rejected: see [Checkpoints](#checkpoints).
- **The relay as a grain, a grain service, or a hosted service only inside the silo.** Rejected: see
  [Where it runs](#where-it-runs).
- **A lease row with an expiry.** Rejected: it works, but needs heartbeats and agreeing clocks. **A row lock** held
  for the claim is worse: it holds a transaction id, which holds back the relay's own horizon.
- **Upcast events before they're published.** Rejected: see [The format on the wire](#the-format-on-the-wire).
- **The CloudEvents SDK's `CloudEvent` as the publisher's type.** Rejected: a runtime dependency for a record that
  Cairn can define, and an adapter can map in a few lines.
- **A broker client in Cairn, such as Kafka.** Rejected for version 2: each brings a dependency and its versions to
  every user. Orleans Streams has neither: the relay already shares the Orleans version, and the stream provider
  chooses the broker.
- **A dead-letter queue.** Rejected: an event set aside is an event a consumer never sees in order.
- **A `relayRole` on `Create.JournalTable`**, or `Create.JournalTable` granting every role that has relay rights.
  Rejected: it ties the journal's helper to the relay, and still leaves the tables catalogued before it ungranted.
  **`ALTER DEFAULT PRIVILEGES`** is rejected as well: it depends on which role creates the tables, and can't be seen in
  their migration. **Granting in Cairn's own migration** can't work: it doesn't know the relay's role.
- **The index name `<table>_transaction_id_position_idx`.** Rejected: its 28 bytes after a 49-byte table name are
  past PostgreSQL's 63. `_relay_idx` leaves 59.
- **No budget for the append path, only a measurement.** Rejected: every silo pays it, so it has a limit.
- **The column and the index in one migration, in its transaction.** Rejected: the index build would block every
  append to a large table until it's done. **`CREATE INDEX CONCURRENTLY` without the check for an invalid index** is
  rejected too: a build that failed once would be skipped for good.

## Consequences

- **Every journal table changes shape**, by two Cairn migrations over the catalog and in `Create.JournalTable`: the
  column, and the index `<table>_relay_idx`. The name rules in `JournalTableName` hold. Appends go on while the index
  is built, but the build takes longer than an ordinary one, and waits for transactions already running on the
  table; the upgrade notes say so. The schema version the startup validation needs goes up.
- **Cairn's first migration outside a transaction.** If it stops partway, some tables have the index and some don't,
  and running it again finishes them. #52 tests that it runs outside a transaction even when the application's runner
  uses one transaction per session (`TransactionPerSession`), or documents that it can't.
- **A new schema, `relays`**, with one table, created by Cairn's migration, which stops if the name is taken, as the
  `snapshots` schema does.
- **Five packages.** `AGENTS.md`, [Build](../agents/build.md), [`docs/design.md`](../design.md) (its components and
  the reasons for the packages), the README, and the release (#55) change with #51.
- **A third database role.** [Security](../agents/security.md), [Schema migrations](../agents/schema-migrations.md),
  and the roles in [`docs/design.md`](../design.md#roles-and-least-privilege) gain the relay's role and
  `Create.RelayAccess`.
- **Operators** run the relay with a session connection to the primary, and watch for long transactions, which show
  as lag, not as lost events. Consumers deduplicate on `id`, and order on `aggregateversion`.
- A broker other than Orleans Streams is an `IJournalEventPublisher` the application writes.
- Another strategy or database is a strategy class that passes the contract's tests, and an ADR of its own when it
  changes the schema, the rights, or the append path. The loop, the publisher, and the telemetry don't change.
- What changes with the work that follows:
  - #51: the two packages, and their test projects;
  - #52: the migration, `Create.RelayAccess`, the strategy, the loop, the contract's tests;
  - #53: the startup checks, the health check, the telemetry, and the append budget;
  - #54: [`docs/design.md`](../design.md) gets a section on the relay, and the README a way to run it.
