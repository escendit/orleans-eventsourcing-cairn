# Escendit.Orleans.EventSourcing.Cairn.PostgreSQL

The PostgreSQL journal store for `Escendit.Orleans.EventSourcing.Cairn`: appends with optimistic concurrency, and
streamed reads of an aggregate's events. The tables come from
`Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Migrations`.

Register an `NpgsqlDataSource` for the silo's role, then the store. The options name the data source, never a
connection string:

```csharp
services.AddSingleton(NpgsqlDataSource.Create(connectionString));   // or keyed: AddKeyedSingleton("journal", ...)
services.AddCairnPostgreSqlJournal();   // or: options => options.DataSourceKey = "journal"
```

The silo's role needs only `SELECT` and `INSERT` on the journal tables, and `SELECT` on `journals.aggregates` and
`journals.schema_version`, which `Create.JournalTable` grants. The store runs no DDL.

`AddCairnPostgreSqlJournal()` also registers the journal's checks, which the silo runs when it starts, through the same
data source, so they see the rights of the same role. They only read: Cairn's schema version, the catalog, and each
journal table's columns and rights. They report a missing table, row, column, or right, and rights the store doesn't
need: `UPDATE`, `DELETE`, `TRUNCATE`, owning a table, or being a superuser. Run the silo as a role of its own, not as
the role that runs the migrations.

A store comes with its validators, so `AddCairnPostgreSqlJournal()` throws if another journal store or validator is
already registered: the PostgreSQL checks never stand in for another store's.

To erase an organization's events from every journal table, register the eraser with a data source of its own, for a
role that may `DELETE`, and call `IJournalEraser.EraseOrganizationAsync("org-01", cancellationToken)` when the
application decides to. To erase it from some aggregate types only, as whole streams, list them:
`EraseOrganizationAsync("org-01", ["sales.order"], cancellationToken)`. Stop writing for the organization first:

```csharp
services.AddKeyedSingleton("journal_eraser", NpgsqlDataSource.Create(eraserConnectionString));
services.AddCairnPostgreSqlJournalEraser(options => options.DataSourceKey = "journal_eraser");
```

The documentation is in the [repository's README](https://github.com/escendit/orleans-eventsourcing-cairn/blob/main/README.md): see
[Database roles](https://github.com/escendit/orleans-eventsourcing-cairn/blob/main/README.md#database-roles), [Configuration](https://github.com/escendit/orleans-eventsourcing-cairn/blob/main/README.md#configuration),
[Startup checks and health](https://github.com/escendit/orleans-eventsourcing-cairn/blob/main/README.md#startup-checks-and-health), and
[Erasing an organization](https://github.com/escendit/orleans-eventsourcing-cairn/blob/main/README.md#erasing-an-organization).
