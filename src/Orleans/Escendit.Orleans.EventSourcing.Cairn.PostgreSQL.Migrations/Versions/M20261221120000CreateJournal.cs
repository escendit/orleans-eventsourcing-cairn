// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Migrations.Versions;

using Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Migrations.Journal;
using FluentMigrator;

/// <summary>
/// Creates the <c>journal</c> schema, the catalog <c>journal.aggregates</c>, and the <c>bigint</c> sequence
/// <c>journal.position</c> that every journal table shares.
/// </summary>
/// <remarks>
/// Never edit it once merged; a change is a new migration. The constraints are named, so FluentMigrator's naming
/// conventions don't apply.
/// </remarks>
[Migration(20261221120000, "Create the journal schema, catalog, and position sequence")]
internal sealed class M20261221120000CreateJournal : Migration
{
    /// <inheritdoc />
    public override void Up()
    {
        Create.Schema(JournalSchema.Name);

        Create.Table(JournalSchema.Catalog).InSchema(JournalSchema.Name)
            .WithColumn("aggregate_type").AsString().NotNullable().PrimaryKey("aggregates_pkey")
            .WithColumn("table_name").AsString().NotNullable()
            .WithColumn("created_at").AsDateTimeOffset().NotNullable().WithDefault(SystemMethods.CurrentDateTimeOffset);
        Create.UniqueConstraint("aggregates_table_name_key")
            .OnTable(JournalSchema.Catalog).WithSchema(JournalSchema.Name)
            .Column("table_name");

        // PostgreSQL's sequences are bigint by default.
        Create.Sequence(JournalSchema.PositionSequence).InSchema(JournalSchema.Name);
    }

    /// <inheritdoc />
    /// <remarks>
    /// Drops the catalog, which lists the journal tables. It fails while any journal table is left in the schema:
    /// roll back the application's migrations, which delete them, first.
    /// </remarks>
    public override void Down()
    {
        Delete.Sequence(JournalSchema.PositionSequence).InSchema(JournalSchema.Name);
        Delete.Table(JournalSchema.Catalog).InSchema(JournalSchema.Name);
        Delete.Schema(JournalSchema.Name);
    }
}
