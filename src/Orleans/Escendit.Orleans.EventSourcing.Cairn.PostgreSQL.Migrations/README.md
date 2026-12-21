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

Then create one journal table per aggregate type in the application's migrations, and grant it to the silo's role:

```csharp
[Migration(20270115093000)]
public sealed class M20270115093000CreateSalesOrderJournal : Migration
{
    public override void Up() => Create.JournalTable("sales.order", role: "sales_silo");

    public override void Down() => Delete.JournalTable("sales.order");
}
```

See the [repository](https://github.com/escendit/orleans-eventsourcing-cairn) for the documentation.
