// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Migrations.Versions;

using FluentMigrator;

/// <summary>
/// Creates the <c>journal</c> schema, the catalog <c>journal.aggregates</c>, and the <c>bigint</c> sequence
/// <c>journal.position</c> that every journal table shares.
/// </summary>
/// <remarks>
/// The SQL is written out, not generated, so this migration does the same thing whatever FluentMigrator version runs
/// it. Never edit it once merged; a change is a new migration.
/// </remarks>
[Migration(20261221120000, "Create the journal schema, catalog, and position sequence")]
internal sealed class M20261221120000CreateJournal : Migration
{
    /// <inheritdoc />
    public override void Up() =>
        Execute.Sql(
            """
            CREATE SCHEMA journal;

            CREATE TABLE journal.aggregates (
                aggregate_type text NOT NULL,
                table_name text NOT NULL,
                created_at timestamptz NOT NULL DEFAULT now(),
                CONSTRAINT aggregates_pkey PRIMARY KEY (aggregate_type),
                CONSTRAINT aggregates_table_name_key UNIQUE (table_name)
            );

            CREATE SEQUENCE journal.position AS bigint;
            """);

    /// <inheritdoc />
    /// <remarks>
    /// Drops the catalog, which lists the journal tables. It fails while any journal table is left in the schema:
    /// roll back the application's migrations, which delete them, first.
    /// </remarks>
    public override void Down() =>
        Execute.Sql(
            """
            DROP SEQUENCE journal.position;
            DROP TABLE journal.aggregates;
            DROP SCHEMA journal;
            """);
}
