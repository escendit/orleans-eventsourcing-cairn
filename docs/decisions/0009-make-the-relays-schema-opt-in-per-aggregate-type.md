# 0009. Make the relay's schema opt-in, per aggregate type

- Status: Accepted
- Date: 2026-12-25
- Issue: #53

## Context

[ADR 0007](0007-relay-the-journal-through-a-strategy.md) gives every journal table the relay's column,
`transaction_id xid8 NOT NULL DEFAULT pg_current_xact_id()`, and its index `<table>_relay_idx
(transaction_id, position)`, through two Cairn migrations over the catalog and in `Create.JournalTable`. Every silo
pays for them, whether a relay runs or not, so the ADR sets a budget on the append path: at most 10 % slower than
version 1.

#53 measured it (see the [benchmarks](../benchmarks.md#results-relay)). One run put 100-event writes 11.9 % slower;
a second run, 3.3 % slower; a `pgbench` check, 0.4 %. The cost is small, but it isn't zero, and an application that
never relays an aggregate type has no reason to pay it, or to carry a column and an index it never reads. Nor does
it need its tables locked, and an index built over every event, when it upgrades to version 2.

Neither of the two migrations is in a release yet: the only release is version 1's.

## Decision

The relay's column and index become **opt-in, per aggregate type**, in the application's own migrations. Cairn's
migrations no longer touch the journal tables.

- **Cairn's migration** `M20261224100000` only creates the `relays` schema and `relays.checkpoints`, and is renamed
  for what it does. `M20261224100100`, which builds the index on every catalogued table, is deleted. Both are edited
  before any release, as [ADR 0005](0005-name-the-journal-schema-journals.md) renamed the schema: this is the second
  exception to the rule that a merged migration is never edited, and
  [Schema migrations](../agents/schema-migrations.md) names it. The schema version the relay needs is the first
  migration's.
- **`Create.RelaySource("sales.order")`** adds the column and the index to one aggregate type's journal table, and
  **`Delete.RelaySource("sales.order")`** drops them, and the aggregate type's checkpoints. Adding the column is the
  same fast default as before, under the migration's `lock_timeout`. Its index is built the way the migration allows:
  - outside a transaction (`TransactionBehavior.None`), with `CREATE INDEX CONCURRENTLY`, after dropping an invalid
    index a failed build left, as `M20261224100100` did, so appends go on while it builds;
  - in a transaction, with a plain `CREATE INDEX`, which blocks the table's appends until it's built. That's right
    for a table created in the same migration, or a small one, and the helper's documentation says so.
- **`Create.JournalTable` creates the table without them**, as version 1 did. A table the application relays from
  its first event calls `Create.RelaySource` after it, in the same migration.
- **`Create.RelayAccess`** grants as before. The relay's role never needs the right to add the column.
- **The relay reads only aggregate types with the column.** With `AggregateTypes` empty, it reads every catalogued
  aggregate type whose table has the column, and finds one when it next reads the catalog after
  `Create.RelaySource`, starting from its first event. A type listed in `AggregateTypes` without the column is an
  error in the startup checks, which names the helper. A missing or invalid index stays a warning.
- **The silo's startup checks don't change**: they never read the column.
- **The append budget** of ADR 0007 applies to a table with the relay's schema, against the same table without it.
  A table without it is version 1's.

This supersedes part of ADR 0007's
[The transaction horizon](0007-relay-the-journal-through-a-strategy.md#the-transaction-horizon): which
tables get the column and how ("Each journal table gets a column", and the two migrations), and its first
consequence, "Every journal table changes shape". The rest of ADR 0007 stands.

## Alternatives

- **Keep the schema on every table**, as ADR 0007 decided. Rejected: every silo pays for a relay it may never run,
  and every upgrade builds an index over every event.
- **One switch for the whole journal**, such as an option of `AddCairnJournal`. Rejected: FluentMigrator records a
  migration as run whatever its options were, so turning it on later would never add the schema, and turning it off
  wouldn't drop it. It also can't leave out an aggregate type that's never relayed.
- **A new migration that drops the column and the index from every table**, instead of editing the two. Rejected:
  every new database would add the column and drop it again, and PostgreSQL keeps a dropped column in each table's
  catalog for good. Nothing has been released with them.
- **A `relay` parameter on `Create.JournalTable`.** Rejected: it ties the journal's helper to the relay, as ADR 0007
  rejected a `relayRole` on it, and still leaves the tables created before it without a way in.
- **Always build the index concurrently**, so the helper needs `TransactionBehavior.None`. Rejected: a table created
  in the same migration is empty, and its migration would have to give up its transaction for nothing.

## Consequences

- **Upgrading to version 2 changes no journal table.** An application opts each aggregate type in with a migration
  of its own, when it starts relaying it; the upgrade notes say how, and that a concurrent build waits for the
  transactions already running on the table.
- **The silo's append path is version 1's** for every aggregate type that isn't relayed.
- `M20261224100000` changes and `M20261224100100` goes, with their tests. `JournalTableExpressionRootExtensions` loses
  the column and the index; the name check keeps `<table>_relay_idx`, so a table's names stay free for
  `Create.RelaySource`.
- The relay's catalog query and startup checks read which tables have the column. The README, the packages' READMEs,
  [`docs/design.md`](../design.md), [Schema migrations](../agents/schema-migrations.md), and the benchmarks' setup
  change with it.
- #53 decides it; #71 implements it. #53's benchmarks measured the schema on every table, as ADR 0007's code had it;
  since #71, the benchmarks opt their table in with `Create.RelaySource`.
- A database that ran the unreleased migrations, such as a developer's, keeps the column and the index, and
  `M20261224100100` stays in its version table. Recreate it.
