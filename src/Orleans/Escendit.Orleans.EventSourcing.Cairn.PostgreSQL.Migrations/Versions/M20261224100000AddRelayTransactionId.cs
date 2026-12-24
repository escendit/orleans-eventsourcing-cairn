// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Migrations.Versions;

using System.Data;
using Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Journal;
using FluentMigrator;
using Microsoft.Extensions.Options;

/// <summary>
/// Adds <c>transaction_id xid8 NOT NULL DEFAULT pg_current_xact_id()</c> to every catalogued journal table, and
/// creates the <c>relays</c> schema with the relay's checkpoints (see ADR 0007).
/// </summary>
/// <remarks>
/// <para>
/// Never edit it once merged; a change is a new migration. Adding the column changes only the catalog: the default
/// is <c>STABLE</c>, so no table is rewritten, and each existing row reads as this migration's own transaction id,
/// which sorts before every later append. It takes each table's exclusive lock for that moment, so it waits at most
/// <see cref="JournalMigrationOptions.LockTimeout"/> for one, and fails rather than queue behind a long transaction.
/// </para>
/// <para>
/// It fails if a <c>relays</c> schema already exists, so it never shares one with tables Cairn doesn't own. Its index
/// comes with <see cref="M20261224100100CreateRelayIndexes"/>, outside a transaction. <c>Create.JournalTable</c> adds
/// the column to tables created after it.
/// </para>
/// </remarks>
/// <param name="options">The options of Cairn's migrations.</param>
[Migration(20261224100000, "Add the relay's transaction id to every journal table, and the relays schema")]
internal sealed class M20261224100000AddRelayTransactionId(IOptions<JournalMigrationOptions> options) : Migration
{
    private const string Catalog = $"{JournalSchema.Name}.{JournalSchema.Catalog}";

    // Adds the column to every catalogued table. IF NOT EXISTS: an application's migration may have created a table
    // with it already, against an older Cairn schema. The lock keeps an application from adding a table to the
    // catalog meanwhile.
    private const string AddTransactionIds =
        $"""
        DO $$
        DECLARE journal_table text;
        BEGIN
            LOCK TABLE {Catalog} IN SHARE ROW EXCLUSIVE MODE;
            FOR journal_table IN SELECT table_name FROM {Catalog} ORDER BY table_name LOOP
                EXECUTE format(
                    'ALTER TABLE {JournalSchema.Name}.%I ADD COLUMN IF NOT EXISTS {RelaySchema.TransactionIdColumn} {RelaySchema.TransactionIdDefinition}',
                    journal_table);
            END LOOP;
        END
        $$;
        """;

    // Drops the column from every catalogued table, with the relay's index on it if it's still there.
    private const string DropTransactionIds =
        $"""
        DO $$
        DECLARE journal_table text;
        BEGIN
            LOCK TABLE {Catalog} IN SHARE ROW EXCLUSIVE MODE;
            FOR journal_table IN SELECT table_name FROM {Catalog} ORDER BY table_name LOOP
                EXECUTE format(
                    'ALTER TABLE {JournalSchema.Name}.%I DROP COLUMN IF EXISTS {RelaySchema.TransactionIdColumn}',
                    journal_table);
            END LOOP;
        END
        $$;
        """;

    private const string SchemaQuery =
        $"SELECT 1 FROM pg_catalog.pg_namespace WHERE nspname = '{RelaySchema.Name}'";

    private readonly TimeSpan _lockTimeout = options.Value.LockTimeout;

    /// <inheritdoc />
    public override void Up()
    {
        Execute.WithConnection((connection, transaction) =>
            MigrationLockTimeout.Set(connection, transaction, _lockTimeout));
        Execute.WithConnection(EnsureSchemaIsFree);
        Execute.Sql(AddTransactionIds);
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
    /// Drops the checkpoints, so every relay starts again from each journal table's first event, and the column. The
    /// column holds no event data: only the id of the transaction that wrote each row. The schema is dropped without
    /// <c>CASCADE</c>, so the rollback fails if anything Cairn didn't create is left in it.
    /// </remarks>
    public override void Down()
    {
        Execute.WithConnection((connection, transaction) =>
            MigrationLockTimeout.Set(connection, transaction, _lockTimeout));
        Delete.Table(RelaySchema.Checkpoints).InSchema(RelaySchema.Name);
        Delete.Schema(RelaySchema.Name);
        Execute.Sql(DropTransactionIds);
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
