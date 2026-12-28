# Upgrading from version 1

What changes when an application moves from Cairn version 1 (`10.4.2-rc.1`) to version 2: the database, the grains,
and the silo's registration. Version 2 adds [snapshots](../README.md#snapshots) and a
[relay](../README.md#running-the-relay); both are opt-in, and an application that uses neither changes only what
[For grain authors](#for-grain-authors) and [For silo hosts](#for-silo-hosts) list. How version 2 is built, and why, is
in the [design](design.md).

## Before you start

- **Move the six packages together**, to the same version, in every project that references them (see
  [Versioning](../README.md#versioning)).
- **Run Cairn's migrations before you deploy a silo of version 2.** A silo stops when Cairn's schema is older than it
  needs, and works with a newer one, so the migrations can go first while version 1's silos still run.
- **Erase or reset the grain storage of grains under `LogStorage`** (see [For grain authors](#for-grain-authors)).

## The database

### A database created with `10.4.2-rc.1`

`10.4.2-rc.1` created the journal in the schema `journal`. Version 2 names it `journals`, and doesn't upgrade it
([ADR 0005](decisions/0005-name-the-journal-schema-journals.md)). Create the database again, or rename the schema by
hand before you run version 2's migrations:

```sql
ALTER SCHEMA journal RENAME TO journals;
```

The rename keeps the schema's tables, sequence, view, and grants.

### Cairn's migrations

Run Cairn's runner (`AddCairnJournal()`) as before. It applies two migrations that version 1 didn't have:

| Migration | What it does |
| --- | --- |
| `20261223131742`, create the snapshots | Creates the `snapshots` schema, and a snapshot table for every aggregate type already in `journals.aggregates`, with the same name as its journal table. Each is granted `SELECT`, `INSERT`, and `UPDATE` to every role that may append to its journal table, with `USAGE` on the schema. It fails if a schema named `snapshots` already exists: Cairn doesn't share it. |
| `20261224100000`, create the relay's schema | Creates the `relays` schema and `relays.checkpoints`. It fails if a schema named `relays` already exists. **It changes no journal table.** |

Neither rewrites an event. Both run in a transaction, and are quick: they only create schemas and empty tables.

The silo's role needs nothing more for its journal tables. `Create.JournalTable` creates a snapshot table with each
new aggregate type's journal table from now on, and `Delete.JournalTable` deletes it.

### Opting an aggregate type in to the relay

Only if you run a relay. The relay's column and index are opt-in per aggregate type
([ADR 0009](decisions/0009-make-the-relays-schema-opt-in-per-aggregate-type.md)), so an aggregate type that isn't
relayed keeps version 1's table and appends as in version 1.

For each aggregate type you relay, add a migration of your own with `Create.RelaySource`, then grant the relay's role
with `Create.RelayAccess`. On a table that already holds many events, give `Create.RelaySource` a migration of its own
outside a transaction, so its index is built concurrently:

```csharp
[Migration(20270201090000, TransactionBehavior.None)]
public sealed class M20270201090000RelaySalesOrder : Migration
{
    public override void Up() => Create.RelaySource("sales.order");

    public override void Down() => Delete.RelaySource("sales.order");
}

[Migration(20270201090100)]
public sealed class M20270201090100GrantSalesRelay : Migration
{
    public override void Up() => Create.RelayAccess("sales_relay", "sales.order");

    public override void Down() => Delete.RelayAccess("sales_relay");
}
```

`Create.RelaySource` does two things:

1. **It adds the column** `transaction_id xid8 NOT NULL DEFAULT pg_current_xact_id()`. The default is `STABLE`, so
   PostgreSQL adds the column at once, without rewriting the table. It takes the table's exclusive lock for that
   moment, and waits at most 5 seconds for it (`Create.RelaySource(type, lockTimeout)` sets another limit), so it
   fails rather than queue behind a long transaction while every append waits behind it. Every existing row reads as
   that migration's transaction, which sorts before every later append, so the relay publishes the aggregate type from
   its first event.
2. **It builds the index** `<table>_relay_idx (transaction_id, position)`.
   - Outside a transaction (`TransactionBehavior.None`), with `CREATE INDEX CONCURRENTLY`: **appends go on** while it
     builds. The build waits for the transactions already running on the table, with no timeout.
   - In a transaction, FluentMigrator's default, with a plain `CREATE INDEX`, which **blocks the table's appends** until
     it's built. That's right for a table created in the same migration, or a small one. A runner set to
     `TransactionPerSession` runs every migration in one transaction, so it always builds the index this way.

A concurrent build that fails leaves an invalid index behind. **Run the migration again**: it drops an invalid index
and builds it anew, and keeps a column or a valid index that's already there. Until the index is valid, the relay's
startup checks warn, and the relay reads the whole table for every batch.

**What it costs an append.** A table with the relay's column and index adds one index entry per event. #53 measured it
within the benchmarks' noise: +0.0 % for one event a write, +0.5 % for 10, and +3.3 % for 100, in the second of its
runs, and +0.4 % with `pgbench`. The first run's +11.9 % at 100 events didn't repeat (see
[Benchmarks](benchmarks.md#results-relay)). A table that isn't relayed costs what it did in version 1.

### A database that ran a development build of version 2

A database migrated by a development build of version 2 may have the relay's column and index on every journal
table, and `20261224100100` in Cairn's version table, a migration no release has. Create it again.

## For grain authors

- **The builder's methods start with `With`**
  ([ADR 0006](decisions/0006-prefix-the-aggregate-builders-methods-with-with.md)). `Event` is `WithEvent`, and
  `Upcast` is `WithUpcaster`, with the same parameters.
- **The state folds its events**
  ([ADR 0011](decisions/0011-give-the-state-a-typed-envelope.md)). `JournaledAggregate.Apply(TState, TEvent)` and
  `Recorded<TEvent>` are gone. Either:
  - declare the grain `partial`, and give the state a public `Apply` for each event, taking the event or its
    `IJournalEnvelope<TEvent>`. The source generator in the core package writes the grain's `Apply` (see
    [Folding events into the state](../README.md#folding-events-into-the-state)); or
  - override `protected void Apply(TState state, IJournalEnvelope<TEvent> envelope)`, and read the event from
    `envelope.Data`.

  A version 1 grain's `Apply`:

  ```csharp
  protected override void Apply(OrderState state, OrderEvent domainEvent)
  {
      if (domainEvent is OrderPlaced placed)
      {
          state.Placed = true;
          state.Amount = placed.Amount;
      }
  }
  ```

  becomes, on a `partial` grain, the state's own:

  ```csharp
  public void Apply(OrderPlaced placed)
  {
      Placed = true;
      Amount = placed.Amount;
  }
  ```

- **The build checks more.** The package now brings an analyzer and the source generator: an event with no `Apply` on
  the state (`CAIRN001`), or a grain that's neither `partial` nor overrides `Apply` (`CAIRN004`), fails the build, and
  so does a call to Orleans' `RaiseEvent`, `RaiseEvents`, `RaiseConditionalEvent`, `RaiseConditionalEvents`, or
  `ConfirmEvents` on a journal aggregate (`CAIRN007`). The diagnostics are listed in
  [Folding events into the state](../README.md#folding-events-into-the-state).
- **A log stored under `LogStorage` by version 1 can't be read.** It holds `Recorded<TEvent>` entries, and version 2
  keeps `IJournalEnvelope<TEvent>`s. Reset that grain storage, such as a development database's. The journal's
  tables don't change: events stored under `CustomStorage` read as before.
- **Snapshots are opt-in**, with `WithSnapshots(typeInfo, stateVersion)`. Without it, nothing changes. Before you turn
  them on, make sure the state round-trips through its JSON (see [Snapshots](../README.md#snapshots)).
- **A command can set its events' source**, with `JournalRequestContext.SetSource`, in place of
  `EventJournalOptions.Source`. Nothing changes without it.

## For silo hosts

- **Under `CustomStorage`, a journal store needs its `IJournalValidator`**, or the silo stops. A store of your own
  registers one; one with nothing to check registers a validator that returns no findings.
  `AddCairnPostgreSqlJournal()` registers its own.
- **`AddCairnPostgreSqlJournal()` throws** if another `IJournalStore`, `IJournalSnapshotStore`, `IJournalValidator`,
  or `IJournalSnapshotValidator` is already registered. Register your own store and its validators without it.
- **`EventJournalOptions` has three new options** for the background snapshot writes: `SnapshotQueueCapacity`,
  `SnapshotWriters`, and `SnapshotDrainTimeout` (see [Configuration](../README.md#eventjournaloptions)). Their
  defaults fit most silos.
- **New telemetry.** Snapshot reads and writes have spans and metrics of their own, and `cairn.journal.read` and its
  metrics have the attribute `cairn.read.source` (see [Telemetry](../README.md#telemetry)).
- **The silo's role** gets `SELECT`, `INSERT`, and `UPDATE` on its snapshot tables, and `USAGE` on the `snapshots`
  schema, from the migrations. A grain that takes snapshots stops the silo if they're missing.

## Running a relay

The relay is new, and in development for version 2. It runs in a host of its own, or beside a silo, as a role of its
own: see [Running the relay](../README.md#running-the-relay).

## Checklist

- [ ] Rename the schema `journal` to `journals`, or create the database again, if it was created with `10.4.2-rc.1`.
- [ ] Move every Cairn package to the same version 2 version.
- [ ] Run Cairn's migrations, before you deploy a silo of version 2.
- [ ] Rename `Event` and `Upcast` to `WithEvent` and `WithUpcaster`.
- [ ] Declare each grain `partial` and move its `Apply` to the state, or override
      `Apply(TState, IJournalEnvelope<TEvent>)`.
- [ ] Replace any call to Orleans' raise methods on a journal aggregate with `Execute`.
- [ ] Reset the grain storage of grains under `LogStorage`.
- [ ] Register an `IJournalValidator` with a journal store of your own.
- [ ] To take snapshots: `WithSnapshots` on the aggregate types with long streams.
- [ ] To relay: `Create.RelaySource` and `Create.RelayAccess` in your migrations, then the relay's host.
