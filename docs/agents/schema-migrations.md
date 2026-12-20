# Schema migrations

The rules for `Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Migrations`: Cairn's own FluentMigrator migrations,
and the `Create.JournalTable` helper that an application's migrations use.

## Who changes the schema

**Cairn never changes the schema at runtime.** The journal store and the silo run no DDL: no `CREATE`, `ALTER`, or
`DROP`, and no "create the table if it's missing". The application runs the migrations, as a separate step, with a
role that may change the schema. The silo's role only reads and appends (see
[Security → Rules for agents](security.md#rules-for-agents)), and the startup validation only reads.

Two kinds of migrations change the journal:

- **Cairn's own migrations**, in this package: the `journal` schema, the catalog table
  `journal.aggregates (aggregate_type, table_name, created_at)`, the shared `bigint` sequence for `position`, and
  every later change to the shape of the journal tables.
- **The application's migrations**, in the application: one `Create.JournalTable("sales.order")` per aggregate type.
  It creates the table in the current shape and records it in the catalog.

## Version table

Cairn's migrations keep their own version table, separate from the application's, so an application can run its own
FluentMigrator migrations on the same database without the two histories mixing. Never write Cairn's versions to the
application's table, or the other way round.

The startup validation compares the version in Cairn's table with the one the build needs. A newer schema is fine; an
older one stops the silo.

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
- Once merged, a migration is never edited. A fix is a new migration.

## Journal tables

`Create.JournalTable("sales.order")` creates one table per aggregate type, with:

- every column of the design (the CloudEvent attributes, `organization`, `aggregate_id`, `version`, `position`,
  `occurred_at`, `raised_at`, `recorded_at`);
- the primary key `(organization, aggregate_id, version)`, `CHECK (version > 0)`, and a unique index on `id`;
- `recorded_at DEFAULT now()`, and `position` from the shared sequence;
- `data` as `json`, never `jsonb` (see [Orleans → Event data](orleans.md#event-data));
- its row in `journal.aggregates`.

`Delete.JournalTable("sales.order")` reverses it.

- **Table names** are derived from the aggregate type (`sales.order` → `sales_order`), checked against
  `^[a-z][a-z0-9_]*$` and PostgreSQL's 63-byte identifier limit, and quoted. Never build a table name from anything
  else.
- **Grants are parameters.** The caller names the role that gets `SELECT` and `INSERT`. No role name is built in, and
  with no role given, nothing is granted.
- Examples use neutral aggregate types, such as `sales.order`.

## Changing every journal table

A later change to the shape of the journal tables (a new column, a new index) is a Cairn migration that applies to
every table listed in the catalog:

1. `Up()` reads `journal.aggregates` inside the migration's transaction, and applies the change to each table it
   lists, by its quoted `table_name`.
2. `Down()` reads the catalog the same way, and reverses the change on each table.
3. `Create.JournalTable` changes **in the same PR**, so a table created after the migration has the new shape too.
4. The change works on a table with rows: a new column is nullable or has a default, and no existing row is
   rewritten.
5. The tests create journal tables both before and after the migration, and check that they end up with the same
   shape.

## Tests

- Every migration runs **up, down, and up again** on PostgreSQL, in the integration tests, from an empty database and
  from the previous version.
- `Create.JournalTable` and `Delete.JournalTable` are tested the same way, with the catalog row checked too.
- Table name validation is unit-tested, including the 63-byte limit and names that must be rejected.
- Each test uses its own database or schema, so tests run in parallel.
