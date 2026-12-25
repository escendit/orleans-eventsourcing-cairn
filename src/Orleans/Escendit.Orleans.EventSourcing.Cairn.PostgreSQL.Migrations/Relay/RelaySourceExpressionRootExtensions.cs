// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Migrations.Relay;

using System.Data;
using Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Journal;
using Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Migrations.Versions;
using FluentMigrator;
using FluentMigrator.Builders.Create;
using FluentMigrator.Builders.Delete;
using FluentMigrator.Expressions;
using FluentMigrator.Infrastructure;

/// <summary>
/// Opts an aggregate type in to the relay, and out again, in an application's migrations:
/// <c>Create.RelaySource("sales.order")</c> and <c>Delete.RelaySource("sales.order")</c> (see ADR 0009).
/// </summary>
/// <remarks>
/// <para>
/// The relay reads an aggregate type only once its journal table has the relay's column,
/// <c>transaction_id xid8 NOT NULL DEFAULT pg_current_xact_id()</c>, and its index
/// <c>&lt;table&gt;_relay_idx (transaction_id, position)</c>. Neither Cairn's migrations nor
/// <c>Create.JournalTable</c> add them, so an aggregate type that's never relayed never pays for them on its appends.
/// </para>
/// <para>
/// Run Cairn's migrations first. These helpers grant nothing: call <c>Create.RelayAccess</c> too.
/// </para>
/// </remarks>
public static class RelaySourceExpressionRootExtensions
{
    private const string Catalog = $"{JournalSchema.Name}.{JournalSchema.Catalog}";

    private const string Checkpoints = $"{RelaySchema.Name}.{RelaySchema.Checkpoints}";

    // Reads the aggregate type's catalog row, and whether its table exists, and holds the row until the migration's
    // transaction ends, if it has one. Constant, with the aggregate type as a parameter.
    private const string CatalogQuery =
        $"""
        SELECT catalog.table_name,
               EXISTS (
                   SELECT 1 FROM pg_catalog.pg_tables AS journal_table
                   WHERE journal_table.schemaname = '{JournalSchema.Name}'
                     AND journal_table.tablename = catalog.table_name)
        FROM {Catalog} AS catalog
        WHERE catalog.aggregate_type = @aggregate_type
        FOR SHARE
        """;

    // Names the relation that takes the relay index's name in the journal schema, unless it's an index on the journal
    // table. Constant, with the names as parameters.
    private const string TakenIndexNameQuery =
        $"""
        SELECT '{JournalSchema.Name}.' || relation.relname
        FROM pg_catalog.pg_class AS relation
        JOIN pg_catalog.pg_namespace AS namespace ON namespace.oid = relation.relnamespace
        LEFT JOIN pg_catalog.pg_index AS relay_index ON relay_index.indexrelid = relation.oid
        WHERE namespace.nspname = '{JournalSchema.Name}'
          AND relation.relname = @relay_index
          AND relay_index.indrelid IS DISTINCT FROM (
              SELECT journal_table.oid FROM pg_catalog.pg_class AS journal_table
              WHERE journal_table.relnamespace = namespace.oid AND journal_table.relname = @table_name)
        """;

    private const string CheckpointsExistQuery = $"SELECT to_regclass('{Checkpoints}') IS NOT NULL";

    private const string DeleteCheckpoints = $"DELETE FROM {Checkpoints} WHERE aggregate_type = @aggregate_type";

    private static readonly TimeSpan DefaultLockTimeout = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Opts an aggregate type in to the relay: adds the relay's column and index to its journal table, waiting at most
    /// 5 seconds for each lock on the table.
    /// </summary>
    /// <remarks>See <see cref="RelaySource(ICreateExpressionRoot, string, TimeSpan)"/>.</remarks>
    /// <param name="root">The migration's <c>Create</c>.</param>
    /// <param name="aggregateType">The aggregate type, such as <c>sales.order</c>.</param>
    /// <exception cref="ArgumentException">
    /// The table name derived from <paramref name="aggregateType"/> breaks the rules.
    /// </exception>
    public static void RelaySource(this ICreateExpressionRoot root, string aggregateType) =>
        RelaySource(root, aggregateType, DefaultLockTimeout);

    /// <summary>
    /// Opts an aggregate type in to the relay: adds the relay's column,
    /// <c>transaction_id xid8 NOT NULL DEFAULT pg_current_xact_id()</c>, and its index,
    /// <c>&lt;table&gt;_relay_idx (transaction_id, position)</c>, to the aggregate type's journal table.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Adding the column changes only the catalog: its default is <c>STABLE</c>, so the table isn't rewritten, and
    /// each row already in it reads as the migration's own transaction id, which sorts before every later append. So a
    /// relay reads the aggregate type from its first event. It takes the table's exclusive lock for that moment.
    /// </para>
    /// <para>
    /// How the index is built depends on the migration:
    /// </para>
    /// <list type="bullet">
    /// <item><description>
    /// <b>In a transaction</b>, FluentMigrator's default, with a plain <c>CREATE INDEX</c>, which <b>blocks the
    /// table's appends until it's built</b>. That's right for a table created in the same migration, after
    /// <c>Create.JournalTable</c>, or a small one.
    /// </description></item>
    /// <item><description>
    /// <b>Outside a transaction</b>, in a migration marked <see cref="TransactionBehavior.None"/>, with
    /// <c>CREATE INDEX CONCURRENTLY</c>, so appends go on while it's built. The build waits for the transactions
    /// already running on the table, with no timeout. A build that fails leaves an invalid index, which running the
    /// helper again, in either kind of migration, drops and builds again. A runner that holds one transaction for the whole session
    /// (<c>TransactionPerSession</c>) hands the migration that transaction anyway, so the index is built the plain way.
    /// </description></item>
    /// </list>
    /// <para>
    /// <paramref name="lockTimeout"/> is set as PostgreSQL's <c>lock_timeout</c>, in place of the migration's own, while
    /// the column is added and an invalid index is dropped, so the migration fails rather than queue behind a long
    /// transaction while every append waits behind it. In a transaction, it lasts until the transaction ends.
    /// </para>
    /// <para>
    /// When the migration runs, it first checks that the catalog has a row for <paramref name="aggregateType"/> that
    /// names the derived table, that the table exists, and that nothing else in the <c>journals</c> schema takes the
    /// index's name. If not, it throws an <see cref="InvalidOperationException"/> and changes nothing. It can run again:
    /// a column or a valid index that's already there is kept.
    /// </para>
    /// </remarks>
    /// <param name="root">The migration's <c>Create</c>.</param>
    /// <param name="aggregateType">The aggregate type, such as <c>sales.order</c>.</param>
    /// <param name="lockTimeout">How long to wait for each lock on the table: whole milliseconds, from 1 to
    /// <see cref="int.MaxValue"/>.</param>
    /// <exception cref="ArgumentException">
    /// The table name derived from <paramref name="aggregateType"/> breaks the rules.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="lockTimeout"/> isn't whole milliseconds from 1 to <see cref="int.MaxValue"/>.
    /// </exception>
    public static void RelaySource(this ICreateExpressionRoot root, string aggregateType, TimeSpan lockTimeout)
    {
        ArgumentNullException.ThrowIfNull(root);
        var tableName = JournalTableName.FromAggregateType(aggregateType);
        EnsureLockTimeout(lockTimeout);
        var context = GetContext(root);

        context.Expressions.Add(new PerformDBOperationExpression
        {
            Description = $"Add the relay's column and index to the journal table of '{aggregateType}'",
            Operation = (connection, transaction) =>
                Create(GetProcessor(context), connection, transaction, aggregateType, tableName, lockTimeout),
        });
    }

    /// <summary>
    /// Opts an aggregate type out of the relay: drops the relay's column and index from its journal table, and the
    /// relays' checkpoints of the aggregate type, waiting at most 5 seconds for each lock on the table.
    /// </summary>
    /// <remarks>See <see cref="RelaySource(IDeleteExpressionRoot, string, TimeSpan)"/>.</remarks>
    /// <param name="root">The migration's <c>Delete</c>.</param>
    /// <param name="aggregateType">The aggregate type, such as <c>sales.order</c>.</param>
    /// <exception cref="ArgumentException">
    /// The table name derived from <paramref name="aggregateType"/> breaks the rules.
    /// </exception>
    public static void RelaySource(this IDeleteExpressionRoot root, string aggregateType) =>
        RelaySource(root, aggregateType, DefaultLockTimeout);

    /// <summary>
    /// Opts an aggregate type out of the relay: drops the relay's column and index from its journal table, and the
    /// relays' checkpoints of the aggregate type. This reverses
    /// <see cref="RelaySource(ICreateExpressionRoot, string, TimeSpan)"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// No event is deleted: the column holds only the id of the transaction that wrote each row. The checkpoints go,
    /// so a relay that reads the aggregate type again, once it's opted in again, starts from its first event. Stop
    /// relaying the aggregate type first, by taking it out of the relay's <c>AggregateTypes</c> or stopping the relay:
    /// a relay that's reading it fails on the missing column until it next reads the catalog.
    /// </para>
    /// <para>
    /// Outside a transaction (<see cref="TransactionBehavior.None"/>), the index is dropped with
    /// <c>DROP INDEX CONCURRENTLY</c>, which waits for the transactions already running on the table. The column is
    /// dropped under <paramref name="lockTimeout"/>, as PostgreSQL's <c>lock_timeout</c>.
    /// </para>
    /// <para>
    /// When the migration runs, it first checks that the catalog has a row for <paramref name="aggregateType"/> that
    /// names the derived table, and that the table exists. If not, it throws an <see cref="InvalidOperationException"/>
    /// and changes nothing. A column or an index that's already gone doesn't stop it, nor does a <c>relays</c> schema
    /// Cairn's migrations haven't created yet.
    /// </para>
    /// </remarks>
    /// <param name="root">The migration's <c>Delete</c>.</param>
    /// <param name="aggregateType">The aggregate type, such as <c>sales.order</c>.</param>
    /// <param name="lockTimeout">How long to wait for each lock on the table: whole milliseconds, from 1 to
    /// <see cref="int.MaxValue"/>.</param>
    /// <exception cref="ArgumentException">
    /// The table name derived from <paramref name="aggregateType"/> breaks the rules.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="lockTimeout"/> isn't whole milliseconds from 1 to <see cref="int.MaxValue"/>.
    /// </exception>
    public static void RelaySource(this IDeleteExpressionRoot root, string aggregateType, TimeSpan lockTimeout)
    {
        ArgumentNullException.ThrowIfNull(root);
        var tableName = JournalTableName.FromAggregateType(aggregateType);
        EnsureLockTimeout(lockTimeout);
        var context = GetContext(root);

        context.Expressions.Add(new PerformDBOperationExpression
        {
            Description = $"Drop the relay's column and index from the journal table of '{aggregateType}'",
            Operation = (connection, transaction) =>
                Delete(GetProcessor(context), connection, transaction, aggregateType, tableName, lockTimeout),
        });
    }

    // PostgreSQL's lock_timeout is an int of milliseconds, and reads 0 as no timeout.
    private static void EnsureLockTimeout(TimeSpan lockTimeout)
    {
        if (lockTimeout <= TimeSpan.Zero
            || lockTimeout.Ticks % TimeSpan.TicksPerMillisecond != 0
            || lockTimeout.Ticks / TimeSpan.TicksPerMillisecond > int.MaxValue)
        {
            throw new ArgumentOutOfRangeException(
                nameof(lockTimeout),
                lockTimeout,
                $"The lock timeout must be whole milliseconds, from 1 to {int.MaxValue}.");
        }
    }

    private static IMigrationContext GetContext(object root) =>
        root is IMigrationContextAccessor accessor
            ? accessor.GetMigrationContext()
            : throw new InvalidOperationException(
                "The relay source helpers need FluentMigrator's own Create and Delete expression roots.");

    // The statements that name the table run through the migration's processor, on its connection and in its
    // transaction, if any: which ones depends on whether there is one, which only shows when the migration runs.
    private static IMigrationProcessor GetProcessor(IMigrationContext context) =>
        context.QuerySchema as IMigrationProcessor
            ?? throw new InvalidOperationException(
                "The relay source helpers run their statements through FluentMigrator's processor, which this runner "
                + "doesn't provide. Nothing was changed.");

    private static void Create(
        IMigrationProcessor processor,
        IDbConnection connection,
        IDbTransaction? transaction,
        string aggregateType,
        string tableName,
        TimeSpan lockTimeout)
    {
        EnsureJournalTable(connection, transaction, aggregateType, tableName, "Nothing was changed.");
        EnsureIndexNameIsFree(connection, transaction, aggregateType, tableName);

        var table = QualifiedTable(tableName);
        var index = JournalTableName.RelayIndex(tableName);
        var addColumn =
            $"ALTER TABLE {table} ADD COLUMN IF NOT EXISTS {RelaySchema.TransactionIdColumn} "
            + RelaySchema.TransactionIdDefinition;
        var columns = $"ON {table} ({RelaySchema.TransactionIdColumn}, position)";

        MigrationLockTimeout.Set(connection, transaction, lockTimeout);
        if (transaction is not null)
        {
            // The local lock timeout ends with the transaction.
            processor.Execute(addColumn);
            processor.Execute(DropInvalidIndex(tableName));
            processor.Execute($"CREATE INDEX IF NOT EXISTS \"{index}\" {columns}");
            return;
        }

        try
        {
            processor.Execute(addColumn);
            processor.Execute(DropInvalidIndex(tableName));
        }
        finally
        {
            MigrationLockTimeout.Reset(connection, transaction);
        }

        // Waits for the transactions already running on the table, which a lock timeout would make it fail on.
        processor.Execute($"CREATE INDEX CONCURRENTLY IF NOT EXISTS \"{index}\" {columns}");
    }

    private static void Delete(
        IMigrationProcessor processor,
        IDbConnection connection,
        IDbTransaction? transaction,
        string aggregateType,
        string tableName,
        TimeSpan lockTimeout)
    {
        EnsureJournalTable(connection, transaction, aggregateType, tableName, "Nothing was deleted.");

        var index = $"{JournalSchema.Name}.\"{JournalTableName.RelayIndex(tableName)}\"";
        var dropColumn = $"ALTER TABLE {QualifiedTable(tableName)} DROP COLUMN IF EXISTS {RelaySchema.TransactionIdColumn}";
        if (transaction is not null)
        {
            MigrationLockTimeout.Set(connection, transaction, lockTimeout);
            processor.Execute($"DROP INDEX IF EXISTS {index}");
            processor.Execute(dropColumn);
        }
        else
        {
            // Waits for the transactions already running on the table, as a concurrent build does.
            processor.Execute($"DROP INDEX CONCURRENTLY IF EXISTS {index}");
            MigrationLockTimeout.Set(connection, transaction, lockTimeout);
            try
            {
                processor.Execute(dropColumn);
            }
            finally
            {
                MigrationLockTimeout.Reset(connection, transaction);
            }
        }

        DeleteCheckpointsOf(connection, transaction, aggregateType);
    }

    // Quoted, although JournalTableName only returns simple identifiers.
    private static string QualifiedTable(string tableName) => $"{JournalSchema.Name}.\"{tableName}\"";

    // Plain DROP INDEX, which may run in a DO block, unlike its concurrent form: an invalid index serves no query, so
    // it only takes the table's lock for a moment. The block's body is a quoted string, so every quote in it is
    // doubled.
    private static string DropInvalidIndex(string tableName)
    {
        var index = $"{JournalSchema.Name}.\"{JournalTableName.RelayIndex(tableName)}\"";
        var body =
            $"BEGIN IF EXISTS (SELECT 1 FROM pg_catalog.pg_index WHERE indexrelid = to_regclass('{index}') "
            + $"AND NOT indisvalid) THEN DROP INDEX {index}; END IF; END";
        return $"DO '{body.Replace("'", "''", StringComparison.Ordinal)}';";
    }

    private static void EnsureJournalTable(
        IDbConnection connection,
        IDbTransaction? transaction,
        string aggregateType,
        string tableName,
        string nothingChanged)
    {
        using var command = CreateCommand(connection, transaction, CatalogQuery);
        AddParameter(command, JournalSchema.AggregateTypeColumn, aggregateType);

        using var reader = command.ExecuteReader();
        if (!reader.Read())
        {
            throw new InvalidOperationException(
                $"The aggregate type '{aggregateType}' has no row in {Catalog}: create its journal table with "
                + $"Create.JournalTable(\"{aggregateType}\") first. {nothingChanged}");
        }

        var cataloguedTableName = reader.GetString(0);
        if (!string.Equals(cataloguedTableName, tableName, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"The aggregate type '{aggregateType}' is catalogued with the table '{cataloguedTableName}', not "
                + $"'{tableName}'. {nothingChanged}");
        }

        if (!reader.GetBoolean(1))
        {
            throw new InvalidOperationException(
                $"The journal table {JournalSchema.Name}.{tableName} of the aggregate type '{aggregateType}' is in "
                + $"{Catalog} but doesn't exist. {nothingChanged}");
        }
    }

    private static void EnsureIndexNameIsFree(
        IDbConnection connection,
        IDbTransaction? transaction,
        string aggregateType,
        string tableName)
    {
        using var command = CreateCommand(connection, transaction, TakenIndexNameQuery);
        AddParameter(command, "relay_index", JournalTableName.RelayIndex(tableName));
        AddParameter(command, JournalSchema.TableNameColumn, tableName);
        if (command.ExecuteScalar() is string taken)
        {
            throw new InvalidOperationException(
                $"The relay's index of the aggregate type '{aggregateType}' can't be created, because its name is "
                + $"already taken by the relation {taken}. Nothing was changed.");
        }
    }

    private static void DeleteCheckpointsOf(IDbConnection connection, IDbTransaction? transaction, string aggregateType)
    {
        using (var exists = CreateCommand(connection, transaction, CheckpointsExistQuery))
        {
            if (exists.ExecuteScalar() is not true)
            {
                return;
            }
        }

        using var command = CreateCommand(connection, transaction, DeleteCheckpoints);
        AddParameter(command, JournalSchema.AggregateTypeColumn, aggregateType);
        command.ExecuteNonQuery();
    }

    private static IDbCommand CreateCommand(IDbConnection connection, IDbTransaction? transaction, string sql)
    {
        var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        return command;
    }

    private static void AddParameter(IDbCommand command, string name, string value)
    {
        var parameter = command.CreateParameter();
        parameter.ParameterName = name;
        parameter.Value = value;
        command.Parameters.Add(parameter);
    }
}
