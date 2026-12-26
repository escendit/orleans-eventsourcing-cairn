// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Migrations.Versions;

using System.Data;
using Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Journal;
using FluentMigrator;

/// <summary>
/// Creates the <c>relays</c> schema with the relay's checkpoints, <c>relays.checkpoints</c> (see ADR 0007 and ADR
/// 0009).
/// </summary>
/// <remarks>
/// <para>
/// Never edit it once merged; a change is a new migration. It was edited once before any release, as ADR 0009
/// decides: it no longer adds the relay's column to every journal table. An application opts each aggregate type in
/// with <c>Create.RelaySource</c>, in its own migrations, so no journal table changes here.
/// </para>
/// <para>
/// It fails if a <c>relays</c> schema already exists, so it never shares one with tables Cairn doesn't own.
/// </para>
/// </remarks>
[Migration(20261224100000, "Create the relays schema and the relay's checkpoints")]
internal sealed class M20261224100000CreateRelaySchema : Migration
{
    private const string SchemaQuery =
        $"SELECT 1 FROM pg_catalog.pg_namespace WHERE nspname = '{RelaySchema.Name}'";

    /// <inheritdoc />
    public override void Up()
    {
        Execute.WithConnection(EnsureSchemaIsFree);
        Create.Schema(RelaySchema.Name);

        // The constraint is named, so FluentMigrator's naming conventions don't apply.
        const string PrimaryKey = $"{RelaySchema.Checkpoints}{JournalTableName.PrimaryKeySuffix}";
        Create.Table(RelaySchema.Checkpoints).InSchema(RelaySchema.Name)
            .WithColumn("relay").AsString().NotNullable().PrimaryKey(PrimaryKey)
            .WithColumn("aggregate_type").AsString().NotNullable().PrimaryKey(PrimaryKey)
            .WithColumn(RelaySchema.TransactionIdColumn).AsCustom("xid8").NotNullable()
            .WithColumn("position").AsInt64().NotNullable()
            .WithColumn("updated_at").AsDateTimeOffset().NotNullable().WithDefault(SystemMethods.CurrentDateTimeOffset);
    }

    /// <inheritdoc />
    /// <remarks>
    /// Drops the checkpoints, so every relay starts again from each journal table's first event. The schema is dropped
    /// without <c>CASCADE</c>, so the rollback fails if anything Cairn didn't create is left in it. The relay's columns
    /// and indexes stay: roll back the application's <c>Create.RelaySource</c> to drop them.
    /// </remarks>
    public override void Down()
    {
        Delete.Table(RelaySchema.Checkpoints).InSchema(RelaySchema.Name);
        Delete.Schema(RelaySchema.Name);
    }

    private static void EnsureSchemaIsFree(IDbConnection connection, IDbTransaction transaction)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = SchemaQuery;
        if (command.ExecuteScalar() is not null)
        {
            throw new InvalidOperationException(
                $"The schema {RelaySchema.Name} already exists. Cairn creates it for the relay's checkpoints, and "
                + "doesn't share it with tables it doesn't own: rename or drop it, and run the migration again. "
                + "Nothing was changed.");
        }
    }
}
