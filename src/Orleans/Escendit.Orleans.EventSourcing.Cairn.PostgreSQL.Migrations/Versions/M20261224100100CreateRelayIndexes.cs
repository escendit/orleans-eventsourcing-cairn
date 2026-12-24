// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Migrations.Versions;

using System.Data;
using Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Journal;
using FluentMigrator;
using FluentMigrator.Infrastructure;
using Microsoft.Extensions.Options;

/// <summary>
/// Builds the relay's index, <c>&lt;table&gt;_relay_idx (transaction_id, position)</c>, on every catalogued journal
/// table, with <c>CREATE INDEX CONCURRENTLY</c>, so appends go on while it's built (see ADR 0007).
/// </summary>
/// <remarks>
/// <para>
/// Never edit it once merged; a change is a new migration. It runs outside a transaction, which
/// <c>CREATE INDEX CONCURRENTLY</c> needs, so PostgreSQL allows neither a transaction nor a <c>DO</c> block around
/// it: it reads the catalog when it starts, and runs one statement per table. A build waits for the transactions
/// already running on its table.
/// </para>
/// <para>
/// A concurrent build that fails leaves an invalid index behind, which <c>IF NOT EXISTS</c> would then skip. So each
/// table's step first drops the index if it's invalid, waiting at most <see cref="JournalMigrationOptions.LockTimeout"/>
/// for the table's lock, then builds it. If the migration stops partway, some tables have the index and some don't,
/// and running it again finishes them. <c>Create.JournalTable</c> builds the index of a table created after it.
/// </para>
/// <para>
/// A runner that holds one transaction for the whole session can't run it: FluentMigrator runs it inside that
/// transaction. It throws before it changes anything (see <see cref="JournalRunnerOptionsValidator"/>).
/// </para>
/// </remarks>
/// <param name="options">The options of Cairn's migrations.</param>
[Migration(
    20261224100100,
    TransactionBehavior.None,
    "Build the relay's index on every journal table, concurrently and outside a transaction")]
internal sealed class M20261224100100CreateRelayIndexes(IOptions<JournalMigrationOptions> options) : Migration
{
    private readonly TimeSpan _lockTimeout = options.Value.LockTimeout;

    /// <inheritdoc />
    public override void Up()
    {
        Execute.WithConnection(EnsureNoTransaction);
        Execute.WithConnection((connection, transaction) =>
            MigrationLockTimeout.Set(connection, transaction, _lockTimeout));
        foreach (var tableName in ReadCatalogTableNames())
        {
            Execute.Sql(DropInvalidIndex(tableName));
            Execute.Sql(CreateIndex(tableName));
        }

        Execute.WithConnection(MigrationLockTimeout.Reset);
    }

    /// <inheritdoc />
    /// <remarks>
    /// Drops the relay's index from every catalogued table, concurrently. The relay is only slower without it.
    /// </remarks>
    public override void Down()
    {
        Execute.WithConnection(EnsureNoTransaction);
        foreach (var tableName in ReadCatalogTableNames())
        {
            Execute.Sql(
                $"DROP INDEX CONCURRENTLY IF EXISTS {JournalSchema.Name}.\"{JournalTableName.RelayIndex(tableName)}\"");
        }
    }

    // Plain DROP INDEX, which may run in a DO block, unlike its concurrent form: an invalid index serves no query, so
    // it only takes the table's lock for a moment. The names come from JournalTableName, so they're simple
    // identifiers, quoted all the same; the block's body is a quoted string, so every quote in it is doubled.
    private static string DropInvalidIndex(string tableName)
    {
        var index = $"{JournalSchema.Name}.\"{JournalTableName.RelayIndex(tableName)}\"";
        var body =
            $"BEGIN IF EXISTS (SELECT 1 FROM pg_catalog.pg_index WHERE indexrelid = to_regclass('{index}') "
            + $"AND NOT indisvalid) THEN DROP INDEX {index}; END IF; END";
        return $"DO '{body.Replace("'", "''", StringComparison.Ordinal)}';";
    }

    private static string CreateIndex(string tableName) =>
        $"CREATE INDEX CONCURRENTLY IF NOT EXISTS \"{JournalTableName.RelayIndex(tableName)}\" "
        + $"ON {JournalSchema.Name}.\"{tableName}\" ({RelaySchema.TransactionIdColumn}, position)";

    private static void EnsureNoTransaction(IDbConnection connection, IDbTransaction? transaction)
    {
        if (transaction is not null)
        {
            throw new InvalidOperationException(
                "Cairn's migration that builds the relay's index on every journal table must run outside a "
                + "transaction, since PostgreSQL only builds an index concurrently outside one, but the runner "
                + "holds one for the whole session (TransactionPerSession). Run Cairn's migrations in a runner of "
                + "their own, with one transaction per migration, FluentMigrator's default. Nothing was changed.");
        }
    }

    // Reads the catalog through the migration's processor, when the migration starts, so the statements can be one
    // per table. Each table name is derived again from its aggregate type, the only way a table name is built, and
    // must match the catalog's.
    private List<string> ReadCatalogTableNames()
    {
        var context = Execute is IMigrationContextAccessor accessor
            ? accessor.GetMigrationContext()
            : throw new InvalidOperationException("The migration needs FluentMigrator's own expression roots.");
        var processor = context.QuerySchema as IMigrationProcessor
            ?? throw new InvalidOperationException(
                "The migration reads the journal catalog through FluentMigrator's processor, which this runner "
                + "doesn't provide.");

        using var data = processor.ReadTableData(JournalSchema.Name, JournalSchema.Catalog);
        List<string> tableNames = [];
        foreach (DataRow row in data.Tables[0].Rows)
        {
            var aggregateType = (string)row[JournalSchema.AggregateTypeColumn];
            var tableName = (string)row[JournalSchema.TableNameColumn];
            if (!string.Equals(JournalTableName.FromAggregateType(aggregateType), tableName, StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"The aggregate type '{aggregateType}' is catalogued with the table '{tableName}', which isn't "
                    + "the name derived from it. Nothing was changed.");
            }

            tableNames.Add(tableName);
        }

        tableNames.Sort(StringComparer.Ordinal);
        return tableNames;
    }
}
