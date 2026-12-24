# Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Migrations

The FluentMigrator migrations for the `Escendit.Orleans.EventSourcing.Cairn` PostgreSQL journal, with a version table
of their own, and the `Create.JournalTable` helper for an application's migrations.

Run Cairn's migrations in a runner of their own, before the application's:

```csharp
services.AddFluentMigratorCore()
    .ConfigureRunner(runner => runner
        .AddPostgres()
        .WithGlobalConnectionString(connectionString)
        .AddCairnJournal());
```

Keep FluentMigrator's default of one transaction per migration: one of Cairn's migrations builds an index on every
journal table concurrently, which PostgreSQL only allows outside a transaction, so Cairn's runner rejects
`TransactionPerSession`.

Then create one journal table per aggregate type in the application's migrations, and grant it to the silo's role:

```csharp
[Migration(20270115093000)]
public sealed class M20270115093000CreateSalesOrderJournal : Migration
{
    public override void Up() => Create.JournalTable("sales.order", role: "sales_silo");

    public override void Down() => Delete.JournalTable("sales.order");
}
```

The role gets `SELECT` and `INSERT` on the table, and what the store and the silo's startup checks need: `USAGE` on
the `journals` schema and sequence, and `SELECT` on `journals.aggregates` and `journals.schema_version`, the view that
reports Cairn's schema version. `Create.JournalTable` also creates the aggregate type's snapshot table,
`snapshots.sales_order`, and grants the role `SELECT`, `INSERT`, and `UPDATE` on it, never `DELETE`, and `USAGE` on
the `snapshots` schema. Run Cairn's migrations before you deploy a silo that needs them: a silo stops when
Cairn's schema is older than it needs.

To relay the journal to a broker (`Escendit.Orleans.EventSourcing.Cairn.Relay`), grant the relay's own role in the
same migrations, and again in each migration that adds an aggregate type:

```csharp
Create.RelayAccess("sales_relay");                  // every catalogued aggregate type
Create.RelayAccess("sales_relay", "sales.order");   // or the listed ones only
Delete.RelayAccess("sales_relay");                  // in Down()
```

The role gets `SELECT` on the journal tables, the catalog, and `journals.schema_version`, `SELECT`, `INSERT`, and
`UPDATE` on `relays.checkpoints`, and `USAGE` on both schemas. It can't change or delete an event.

The documentation is in the [repository's README](https://github.com/escendit/orleans-eventsourcing-cairn/blob/main/README.md): see [Quick start](https://github.com/escendit/orleans-eventsourcing-cairn/blob/main/README.md#quick-start),
[Database roles](https://github.com/escendit/orleans-eventsourcing-cairn/blob/main/README.md#database-roles), and [Configuration](https://github.com/escendit/orleans-eventsourcing-cairn/blob/main/README.md#journalmigrationoptions).
