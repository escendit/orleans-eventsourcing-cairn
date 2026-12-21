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

The silo's role needs only `SELECT` and `INSERT` on the journal tables, which `Create.JournalTable` grants. The store
runs no DDL.

See the [repository](https://github.com/escendit/orleans-eventsourcing-cairn) for the documentation.
