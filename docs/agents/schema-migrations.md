# Schema migrations

The rules for `Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Migrations`: Cairn's own FluentMigrator migrations,
and the `Create.JournalTable` helper that an application's migrations use.

## Who changes the schema

**Cairn never changes the schema at runtime.** The journal store and the silo run no DDL: no `CREATE`, `ALTER`, or
`DROP`, and no "create the table if it's missing". The application runs the migrations, as a separate step, with a
role that may change the schema. The silo's role only reads and appends (see
[Security → Rules for agents](security.md#rules-for-agents)), and the startup validation only reads.

Two kinds of migrations change the journal:

- **Cairn's own migrations**, in this package: the `journals` schema, the catalog table
  `journals.aggregates (aggregate_type, table_name, created_at)`, the shared `bigint` sequence for `position`, the
  view `journals.schema_version`, the `snapshots` schema with the snapshot tables of aggregate types catalogued before
  it, the `relays` schema with the relay's checkpoints (see [Relay](#relay)), and every later change to the shape of
  the journal and snapshot tables.
- **The application's migrations**, in the application: one `Create.JournalTable("sales.order")` per aggregate type.
  It creates the journal table and the snapshot table in the current shape, and records them in the catalog. An
  aggregate type the application relays also gets `Create.RelaySource("sales.order")`, which adds the relay's column
  and index to its journal table.

## Version table

Cairn's migrations keep their own version table, separate from the application's, so an application can run its own
FluentMigrator migrations on the same database without the two histories mixing. Never write Cairn's versions to the
application's table, or the other way round.

- The table is `public.cairn_version_info` by default. `JournalMigrationOptions` changes the schema and the table name
  at setup; both must match `^[a-z][a-z0-9_]*$`, the schema can't be `journals` or `snapshots`, and the table name
  leaves room for its unique index, `<table>_version_key`, within 63 bytes. The schema must already exist:
  FluentMigrator doesn't own it, so Cairn's migrations can create and drop the `journals` and `snapshots` schemas
  themselves.
- A FluentMigrator runner keeps one version table, so Cairn's migrations run in a runner of their own,
  `AddCairnJournal(...)`, **before** the application's runner:

  ```csharp
  var services = new ServiceCollection()
      .AddFluentMigratorCore()
      .ConfigureRunner(runner => runner
          .AddPostgres()
          .WithGlobalConnectionString(connectionString)
          .AddCairnJournal(options => options.VersionTableSchemaName = "public"));
  ```

- Cairn's migrations are `internal`, so they aren't API surface. `AddCairnJournal` lists them through an
  `IMigrationSourceItem`, because FluentMigrator's assembly scan only sees public types.

The startup validation compares Cairn's schema version with the one the build needs. A newer schema is fine; an
older one stops the silo.

- The silo's role reads the version from the view `journals.schema_version`, `SELECT max(version)` over Cairn's
  version table, and has no right on the version table itself (see
  [ADR 0003](../decisions/0003-expose-the-schema-version-to-the-silo-role.md)). The view reads the table live, so a
  later Cairn migration raises the version it reports without changing the view.
- The version the build needs is `JournalSchema.RequiredVersion`, the version of Cairn's latest migration. A unit test
  keeps the two equal, so a new Cairn migration must raise it.

## Names

- A migration class is named `M<yyyyMMddHHmmss><PascalCaseTitle>`, and its `[Migration]` version is the same
  timestamp: `M20270115093000CreateJournalSchema` with `[Migration(20270115093000)]`.
- The timestamp is UTC, when the migration was written. It's never reused, and never changed once merged.
- The title says what the migration does, in PascalCase: `AddTraceStateColumn`, not `Update3`.
- One migration per file, named after the class.

## Every migration has a `Down()`

- Every migration implements `Down()`, which reverses `Up()` exactly. No `Migration` without one, and no
  `AutoReversingMigration` for a change it can't reverse.
- A migration never deletes event data on the way up. A `Down()` that has to drop a column or table that holds data
  says so in a comment, and the PR calls it out.
- Once merged, a migration is never edited. A fix is a new migration. There are two exceptions, both before any
  release had the migrations: renaming the schema to `journals`
  ([ADR 0005](../decisions/0005-name-the-journal-schema-journals.md)), and making the relay's schema opt-in, which
  edited `M20261224100000` and deleted `M20261224100100`
  ([ADR 0009](../decisions/0009-make-the-relays-schema-opt-in-per-aggregate-type.md)).

## Journal tables

`Create.JournalTable("sales.order")` creates one table per aggregate type, with:

- every column of the design (the CloudEvent attributes, `organization`, `aggregate_id`, `version`, `position`,
  `occurred_at`, `raised_at`, `recorded_at`);
- the primary key `(organization, aggregate_id, version)`, `CHECK (version > 0)`, and a unique constraint on `id`,
  named as PostgreSQL would: `sales_order_pkey`, `sales_order_version_check`, `sales_order_id_key`;
- `recorded_at DEFAULT CURRENT_TIMESTAMP` (the same as `now()`), and `position` from the shared sequence;
- `data` as `json`, never `jsonb` (see [Orleans → Event data](orleans.md#event-data));
- its row in `journals.aggregates`.

Before it creates anything, `Create.JournalTable` checks at migration time that every name it would use is free: no
table, index, or sequence in `journals` is named `<table>`, `<table>_pkey`, or `<table>_id_key`, and the catalog has
no row for the aggregate type or the table name. A rule on names can't prevent every collision (`sales.order.pkey`
gets the table `sales_order_pkey`, the name of `sales.order`'s primary key), so the check names what's taken, throws,
and the migration's transaction rolls back with nothing created.

`Delete.JournalTable("sales.order")` reverses it. When the migration runs, it first checks that `journals.aggregates`
has a row for the aggregate type that names the derived table, and that the table exists. Only then does it delete the
catalog row and drop the table with its event data. If a check fails, it throws and the migration's transaction rolls
back, so it never drops a table that isn't this aggregate type's journal table (`sales_order` derives the same table
name as `sales.order`). The grants on the shared schema, sequence, catalog, and version view stay, since other journal
tables still need them.

## Snapshot tables

Each catalogued aggregate type has a snapshot table with its journal table's name, in the `snapshots` schema
(`snapshots.sales_order`), as [ADR 0004](../decisions/0004-store-snapshots-as-a-cache-of-state.md) decides. The
catalog doesn't change: it lists the journal table, and the snapshot table has the same name.

- **Shape:** `organization text`, `aggregate_id text`, `version integer`, `event_id uuid`, `state_version integer`,
  `state_hash text`, `data json`, `recorded_at timestamptz DEFAULT now()`, all `NOT NULL`. The primary key
  `<table>_pkey` is `(organization, aggregate_id)`, one snapshot per stream, and the one check,
  `<table>_version_check`, is `CHECK (version > 0 AND state_version > 0)`. No foreign key to the journal table.
- **One statement.** `SnapshotTable.CreateStatement` is a `format()` string that both Cairn's migration and
  `Create.JournalTable` run, so the two always give the same shape. A change of shape is a new Cairn migration over
  the catalog, as for the journal tables, and a new statement for `Create.JournalTable` in the same PR.
- **The schema is Cairn's.** `M20261223131742CreateSnapshots` fails if a `snapshots` schema already exists, and never
  shares it. It creates a snapshot table for every aggregate type in the catalog, and grants it to every role that
  has `INSERT` on the journal table.
- **`Create.JournalTable`** creates the snapshot table only if the `snapshots` schema exists. An application's
  migration may run against an older Cairn schema; then Cairn's migration creates the snapshot table later, from the
  catalog. The name check covers the `snapshots` schema too.
- **`Delete.JournalTable`** drops the snapshot table, with its snapshots, before the journal table. A snapshot is a
  cache, so a snapshot table that's already gone, or a `snapshots` schema that doesn't exist yet, doesn't stop it.
- **Grants.** With a role, `Create.JournalTable` grants it `SELECT`, `INSERT`, and `UPDATE` on the snapshot table and
  `USAGE` on `snapshots`, never `DELETE`. The eraser's role needs `SELECT` and `DELETE` on every snapshot table and
  `USAGE` on `snapshots`; the application grants those, as it does the journal tables'.
- **Raw SQL.** FluentMigrator's builders can't create a table only if its schema exists, or loop over the catalog,
  so the snapshot table is created with the statement above, in a `DO` block. The constraints are named in it.

Cairn's migrations and `Create.JournalTable` use FluentMigrator's builders (`Create.Schema`, `Create.Table`,
`Create.UniqueConstraint`, `Create.Sequence`, and their `Delete` counterparts) wherever FluentMigrator has one. Raw SQL
is left only for what it can't express: the `CHECK` constraint, the grants, and the loops over the catalog below. Every
constraint is named explicitly, so FluentMigrator's naming conventions (`PK_...`, `UC_...`) never apply. The
integration tests check the resulting shape, so a FluentMigrator update that changes it fails them.

Rolling Cairn's migrations back to before `M20261221120000CreateJournal` fails while any journal table is left
(`DROP SCHEMA` without `CASCADE`). Roll the application's migrations back first. Rolling back
`M20261223131742CreateSnapshots` drops every catalogued snapshot table with its snapshots, which costs replays and
nothing else, and fails if anything else is left in `snapshots`.

- **Table names** are derived from the aggregate type (`sales.order` → `sales_order`), checked against
  `^[a-z][a-z0-9_]*$`, and quoted. Never build a table name from anything else. A table name is at most 49 bytes, so
  every name derived from it, up to `<table>_version_check`, fits PostgreSQL's 63-byte identifier limit and is never
  truncated. `aggregates`, `position`, and `schema_version`, the shared catalog, sequence, and version view, are
  rejected.
- **Grants are parameters.** The caller names the role that gets `SELECT` and `INSERT` on the table, and what it needs
  to use it: `USAGE` on the `journals` schema and the `position` sequence, and `SELECT` on `journals.aggregates` and
  `journals.schema_version`, which the startup validation reads. The view is granted only if it exists, since an
  application's migration may run against an older Cairn schema; the Cairn migration that creates it grants it to
  every role that already reads the catalog. No role name is built in, and with no role given, nothing is granted.
  `public` is rejected: PostgreSQL reads it, even quoted, as `PUBLIC`, every role.
- Examples use neutral aggregate types, such as `sales.order`.

## Relay

The relay's transaction horizon ([ADR 0007](../decisions/0007-relay-the-journal-through-a-strategy.md)) needs a
column and an index on each journal table it reads, and a schema of its own. Only the schema is Cairn's; the column and
the index are opt-in, per aggregate type, in the application's migrations
([ADR 0009](../decisions/0009-make-the-relays-schema-opt-in-per-aggregate-type.md)):

- **`M20261224100000CreateRelaySchema`**: the `relays` schema, and
  `relays.checkpoints (relay, aggregate_type, transaction_id, position, updated_at)` with the primary key
  `checkpoints_pkey (relay, aggregate_type)`. It fails if `relays` already exists, and changes no journal table.
- **`Create.RelaySource("sales.order")`**, in `Migrations/Relay/RelaySourceExpressionRootExtensions.cs`, adds
  `transaction_id xid8 NOT NULL DEFAULT pg_current_xact_id()` (`ADD COLUMN IF NOT EXISTS`) and
  `<table>_relay_idx (transaction_id, position)` to one aggregate type's journal table. The default is `STABLE`, so no
  table is rewritten, and every existing row reads as the migration's own transaction id. When the migration runs, it
  checks the catalog row, the table, and that nothing else takes the index's name, and sets `lock_timeout` (5 seconds,
  or its `lockTimeout`) for the column and for dropping an invalid index left by a failed build. Then:
  - **in a transaction**, a plain `CREATE INDEX IF NOT EXISTS`, which blocks the table's appends until it's built:
    right for a table created in the same migration, after `Create.JournalTable`, or a small one;
  - **outside one** (`TransactionBehavior.None`), `CREATE INDEX CONCURRENTLY IF NOT EXISTS`, with the lock timeout
    reset first, so it waits for the transactions already running on the table.

  Which statements run is only known when the migration runs, so they go through the migration's
  `IMigrationProcessor` (`context.QuerySchema`), on its connection and in its transaction. Running it again after a
  failure finishes what's left.
- **`Delete.RelaySource("sales.order")`** reverses it: the index (concurrently outside a transaction), the column, and
  the aggregate type's rows in `relays.checkpoints`, if the table exists. It deletes no event.
- **`Create.JournalTable`** adds neither. Its name check still covers `<table>_relay_idx`, and a table whose name is a
  catalogued table's relay index name, so the name stays free for `Create.RelaySource`.
- **The schema version** the silo and the relay need is `M20261224100000`'s, `JournalSchema.RequiredVersion` and
  `RelaySchema.RequiredVersion`.
- **No `TransactionPerSession`** on Cairn's runner. `AddCairnJournal` registers `JournalRunnerOptionsValidator`, which
  rejects the option when the runner is resolved, so a later Cairn migration can run outside a transaction.
- **Grants.** `Create.JournalTable` and `Create.RelaySource` grant nothing to the relay's role. The application grants
  it with `Create.RelayAccess(role)` or `Create.RelayAccess(role, aggregateTypes)`, and revokes it with
  `Delete.RelayAccess(role)`, in `Migrations/Relay/RelayAccessExpressionRootExtensions.cs`. They can run again, throw
  for an aggregate type that isn't catalogued, and reject `public`. Call `Create.RelayAccess` again in the migration
  that adds an aggregate type. `pg_read_all_stats`, which lets the relay see other roles' open transactions, is the
  operator's choice: no migration grants it, and the relay's startup checks don't report it
  ([ADR 0008](../decisions/0008-name-a-health-check-per-relay-and-read-open-transactions-optionally.md)).
- **The relay** reads only aggregate types whose table has the column. A type listed in its `AggregateTypes` without
  it is a startup error that names `Create.RelaySource`; a missing or invalid index is a warning.

## Changing every journal table

A later change to the shape of the journal tables (a new column, a new index) is a Cairn migration that applies to
every table listed in the catalog:

1. `Up()` reads `journals.aggregates` inside the migration's transaction, and applies the change to each table it
   lists, by its quoted `table_name`.
2. `Down()` reads the catalog the same way, and reverses the change on each table.
3. `Create.JournalTable` changes **in the same PR**, so a table created after the migration has the new shape too.
4. The change works on a table with rows: a new column is nullable or has a default, and no existing row is
   rewritten.
5. The tests create journal tables both before and after the migration, and check that they end up with the same
   shape.

Write the loop in SQL, as one constant statement, so it runs in the migration's transaction and no SQL is built in C#
(CA2100 stays an error). `format('%I', ...)` quotes each table name, and the lock keeps an application from adding a
table to the catalog while the migration runs:

```csharp
[Migration(20270115093000, "Add the example column to every journal table")]
internal sealed class M20270115093000AddExampleColumn : Migration
{
    public override void Up() =>
        Execute.Sql(
            """
            DO $$
            DECLARE journal_table text;
            BEGIN
                LOCK TABLE journals.aggregates IN SHARE ROW EXCLUSIVE MODE;
                FOR journal_table IN SELECT table_name FROM journals.aggregates ORDER BY table_name LOOP
                    EXECUTE format('ALTER TABLE journals.%I ADD COLUMN example text', journal_table);
                END LOOP;
            END
            $$;
            """);

    // Drops the column with its data: say so in the PR.
    public override void Down() =>
        Execute.Sql(
            """
            DO $$
            DECLARE journal_table text;
            BEGIN
                LOCK TABLE journals.aggregates IN SHARE ROW EXCLUSIVE MODE;
                FOR journal_table IN SELECT table_name FROM journals.aggregates ORDER BY table_name LOOP
                    EXECUTE format('ALTER TABLE journals.%I DROP COLUMN example', journal_table);
                END LOOP;
            END
            $$;
            """);
}
```

## Tests

- Every migration runs **up, down, and up again** on PostgreSQL, in the integration tests, from an empty database and
  from the previous version.
- `Create.JournalTable` and `Delete.JournalTable` are tested the same way, with the catalog row checked too.
- Table name validation is unit-tested, including the 49-byte limit and names that must be rejected.
- `Create.JournalTable` is tested against names already taken, in both orders (`sales.order` and
  `sales.order.pkey`, `sales.order` and `sales.order.relay.idx`): the second fails, names the taken name, and changes
  nothing.
- `Create.RelaySource` and `Delete.RelaySource` are tested in a transaction and outside one, on a table with rows (no
  rewrite, an index that's valid), after a failed build, against a locked table, and against a broken catalog.
- A migration that changes every journal table is tested on tables in their earlier shape, with rows: no rewrite
  (`relfilenode` unchanged), and the same shape as a table `Create.JournalTable` creates after it.
- `Delete.JournalTable` is tested against a broken catalog (no row, a row naming another table, a missing table) and an
  aggregate type that derives another's table name: each fails and changes nothing.
- The test applications' migrations follow the same [names](#names) as Cairn's: `M<yyyyMMddHHmmss><Title>` with
  that timestamp as the version, never a sequence number such as `[Migration(1)]`.
- Each test uses its own database or schema, so tests run in parallel. The integration tests' `JournalDatabase`
  creates a database per test and runs Cairn's runner and an application's runner on it.
