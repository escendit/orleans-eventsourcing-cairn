// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Relay.PostgreSQL.TransactionHorizon;

using Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Journal;

/// <summary>
/// The SQL of the transaction horizon (see ADR 0007). The table name is derived and validated by
/// <see cref="JournalTableName"/>, and quoted; every value is a parameter.
/// </summary>
internal sealed class TransactionHorizonStatements
{
    /// <summary>
    /// Reads the catalog: every aggregate type and its table.
    /// </summary>
    public const string Catalog =
        $"SELECT aggregate_type, table_name FROM {JournalSchema.Name}.{JournalSchema.Catalog} ORDER BY aggregate_type";

    /// <summary>
    /// Reads Cairn's schema version.
    /// </summary>
    public const string SchemaVersion = $"SELECT version FROM {JournalSchema.Name}.{JournalSchema.SchemaVersionView}";

    /// <summary>
    /// Tries to take a claim's session lock: <c>$1</c> the class id, <c>$2</c> the key.
    /// </summary>
    public const string TryLock = "SELECT pg_try_advisory_lock($1, $2)";

    /// <summary>
    /// Releases a claim's session lock: <c>$1</c> the class id, <c>$2</c> the key.
    /// </summary>
    public const string Unlock = "SELECT pg_advisory_unlock($1, $2)";

    /// <summary>
    /// Checks that this session still holds a claim's lock: <c>$1</c> the class id, <c>$2</c> the key.
    /// </summary>
    public const string HoldsLock =
        """
        SELECT EXISTS (
            SELECT 1 FROM pg_catalog.pg_locks
            WHERE locktype = 'advisory' AND classid = $1::oid AND objid = $2::oid AND objsubid = 2
              AND pid = pg_backend_pid() AND granted)
        """;

    /// <summary>
    /// Reads a relay's checkpoint of an aggregate type: <c>$1</c> the relay, <c>$2</c> the aggregate type.
    /// </summary>
    public const string ReadCheckpoint =
        $"""
        SELECT transaction_id, position FROM {RelaySchema.Name}.{RelaySchema.Checkpoints}
        WHERE relay = $1 AND aggregate_type = $2
        """;

    /// <summary>
    /// Saves a relay's checkpoint of an aggregate type, only forward: <c>$1</c> the relay, <c>$2</c> the aggregate
    /// type, <c>$3</c> and <c>$4</c> the last published event's transaction id and position. One short statement,
    /// apart from every read.
    /// </summary>
    public const string SaveCheckpoint =
        $"""
        INSERT INTO {RelaySchema.Name}.{RelaySchema.Checkpoints} AS checkpoint
            (relay, aggregate_type, transaction_id, position)
        VALUES ($1, $2, $3, $4)
        ON CONFLICT (relay, aggregate_type) DO UPDATE
        SET transaction_id = excluded.transaction_id, position = excluded.position, updated_at = now()
        WHERE (excluded.transaction_id, excluded.position) > (checkpoint.transaction_id, checkpoint.position)
        """;

    // The columns of a read, in ordinal order.
    private static readonly string[] ReadColumns =
    [
        RelaySchema.TransactionIdColumn,
        "position",
        "organization",
        "aggregate_id",
        "version",
        "id",
        "source",
        "type",
        "datacontenttype",
        "dataschema",
        "partitionkey",
        "data",
        "dataref",
        "correlationid",
        "causationid",
        "traceparent",
        "tracestate",
        "authtype",
        "authid",
        "occurred_at",
        "raised_at",
        "recorded_at",
    ];

    private TransactionHorizonStatements(string tableName)
    {
        // Quoted, although JournalTableName only returns simple identifiers.
        var table = $"{JournalSchema.Name}.\"{tableName}\"";

        // $1 and $2 are the checkpoint, $3 the batch size. One statement, so its rows and the horizon come from one
        // snapshot: every transaction below pg_snapshot_xmin has ended, and every one that commits later has a higher
        // id, so it sorts after the checkpoint.
        Read =
            $"SELECT {string.Join(", ", ReadColumns)} FROM {table} "
            + $"WHERE ({RelaySchema.TransactionIdColumn}, position) > ($1, $2) "
            + $"AND {RelaySchema.TransactionIdColumn} < pg_snapshot_xmin(pg_current_snapshot()) "
            + $"ORDER BY {RelaySchema.TransactionIdColumn}, position LIMIT $3";
    }

    /// <summary>
    /// Gets the read of the next batch of committed events: <c>$1</c> and <c>$2</c> the last published event's
    /// transaction id and position, <c>$3</c> the batch size.
    /// </summary>
    /// <value>The statement.</value>
    public string Read { get; }

    /// <summary>
    /// Builds the statements of an aggregate type's journal table.
    /// </summary>
    /// <param name="aggregateType">The aggregate type, such as <c>sales.order</c>.</param>
    /// <returns>The statements.</returns>
    /// <exception cref="ArgumentException">
    /// The table name derived from <paramref name="aggregateType"/> breaks the rules.
    /// </exception>
    public static TransactionHorizonStatements For(string aggregateType) =>
        new(JournalTableName.FromAggregateType(aggregateType));
}
