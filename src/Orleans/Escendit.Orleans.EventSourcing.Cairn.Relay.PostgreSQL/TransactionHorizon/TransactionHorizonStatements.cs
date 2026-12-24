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

    /// <summary>
    /// Reads the role the relay connects as, and whether it's a superuser.
    /// </summary>
    public const string Role =
        "SELECT current_user::text, rolsuper FROM pg_catalog.pg_roles WHERE rolname = current_user";

    /// <summary>
    /// Reads whether the role has <c>USAGE</c> on the <c>journals</c> and the <c>relays</c> schemas. A schema that
    /// doesn't exist reads as no usage.
    /// </summary>
    public const string SchemaUsage =
        $"""
        SELECT coalesce(bool_or(nspname = '{JournalSchema.Name}' AND has_schema_privilege(oid, 'USAGE')), false),
               coalesce(bool_or(nspname = '{RelaySchema.Name}' AND has_schema_privilege(oid, 'USAGE')), false)
        FROM pg_catalog.pg_namespace WHERE nspname IN ('{JournalSchema.Name}', '{RelaySchema.Name}')
        """;

    /// <summary>
    /// Reads the role's rights on tables of a schema: <c>$1</c> the table names, <c>$2</c> the schema. One row per
    /// table, in order: whether it exists, <c>SELECT</c>, <c>INSERT</c>, <c>UPDATE</c>, <c>DELETE</c>,
    /// <c>TRUNCATE</c>, and whether the role owns it. The tables are looked up in <c>pg_class</c> by name, not with
    /// <c>to_regclass</c>, which fails for a role without <c>USAGE</c> on the schema. The role owns a table when it's
    /// a member of the owner at all: without inheriting its rights, it can still <c>SET ROLE</c> to it.
    /// </summary>
    public const string TableRights =
        """
        SELECT relation.oid IS NOT NULL,
               coalesce(has_table_privilege(relation.oid, 'SELECT'), false),
               coalesce(has_table_privilege(relation.oid, 'INSERT'), false),
               coalesce(has_table_privilege(relation.oid, 'UPDATE'), false),
               coalesce(has_table_privilege(relation.oid, 'DELETE'), false),
               coalesce(has_table_privilege(relation.oid, 'TRUNCATE'), false),
               coalesce(pg_has_role(relation.relowner, 'MEMBER'), false)
        FROM unnest($1::text[]) WITH ORDINALITY AS expected(table_name, ordinal)
        LEFT JOIN pg_catalog.pg_class AS relation
            ON relation.relname = expected.table_name
           AND relation.relnamespace =
               (SELECT namespace.oid FROM pg_catalog.pg_namespace AS namespace WHERE namespace.nspname = $2)
        ORDER BY expected.ordinal
        """;

    /// <summary>
    /// Reads the state of the relay's index on journal tables: <c>$1</c> the table names, <c>$2</c> the index names.
    /// One row per table, in order: <c>missing</c>, <c>invalid</c>, <c>other</c> (not on
    /// <c>(transaction_id, position)</c>), or <c>valid</c>.
    /// </summary>
    public const string RelayIndexes =
        $"""
        SELECT CASE
                   WHEN relay_index.indexrelid IS NULL THEN 'missing'
                   WHEN NOT relay_index.indisvalid THEN 'invalid'
                   WHEN (SELECT array_agg(attribute.attname::text ORDER BY key.ordinal)
                         FROM unnest(relay_index.indkey::int2[]) WITH ORDINALITY AS key(attnum, ordinal)
                         JOIN pg_catalog.pg_attribute AS attribute
                             ON attribute.attrelid = relay_index.indrelid AND attribute.attnum = key.attnum)
                        IS DISTINCT FROM ARRAY['{RelaySchema.TransactionIdColumn}', 'position'] THEN 'other'
                   ELSE 'valid'
               END
        FROM unnest($1::text[], $2::text[]) WITH ORDINALITY AS expected(table_name, index_name, ordinal)
        LEFT JOIN pg_catalog.pg_class AS relation
            ON relation.relname = expected.index_name
           AND relation.relkind = 'i'
           AND relation.relnamespace =
               (SELECT namespace.oid FROM pg_catalog.pg_namespace AS namespace
                WHERE namespace.nspname = '{JournalSchema.Name}')
        LEFT JOIN pg_catalog.pg_index AS relay_index ON relay_index.indexrelid = relation.oid
        ORDER BY expected.ordinal
        """;

    /// <summary>
    /// Selects every column the relay uses from <c>relays.checkpoints</c>, and no row, so a missing column or right
    /// fails.
    /// </summary>
    public const string CheckpointsProbe =
        $"""
        SELECT relay, aggregate_type, transaction_id, position, updated_at
        FROM {RelaySchema.Name}.{RelaySchema.Checkpoints} WHERE false
        """;

    /// <summary>
    /// Reads how old, in seconds, the oldest transaction that holds an id is, in the whole server, and so the oldest
    /// that can hold the horizon back: a running one in <c>pg_stat_activity</c>, or a prepared one. Only the sessions
    /// the role may see count: its own, or every one with <c>pg_read_all_stats</c>. <see langword="null"/> when none
    /// is seen. It reads, and takes no id itself.
    /// </summary>
    public const string TransactionAge =
        """
        SELECT extract(epoch FROM now() - least(
            (SELECT min(xact_start) FROM pg_catalog.pg_stat_activity
             WHERE backend_xid IS NOT NULL AND pid <> pg_backend_pid()),
            (SELECT min(prepared) FROM pg_catalog.pg_prepared_xacts)))::float8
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
        Probe = $"SELECT {string.Join(", ", ReadColumns)} FROM {table} WHERE false";

        // Committed, so visible, and at or above the horizon, so not read yet: held back by an older transaction.
        HeldEventAge =
            $"SELECT coalesce(extract(epoch FROM now() - min(recorded_at)), 0)::float8 FROM {table} "
            + $"WHERE {RelaySchema.TransactionIdColumn} >= pg_snapshot_xmin(pg_current_snapshot())";
        TableName = tableName;
        IndexName = JournalTableName.RelayIndex(tableName);
    }

    /// <summary>
    /// Gets the read of the next batch of committed events: <c>$1</c> and <c>$2</c> the last published event's
    /// transaction id and position, <c>$3</c> the batch size.
    /// </summary>
    /// <value>The statement.</value>
    public string Read { get; }

    /// <summary>
    /// Gets the read of how long, in seconds, the oldest committed event that the horizon holds back has waited since
    /// it was recorded; 0 when none is held back.
    /// </summary>
    /// <value>The statement.</value>
    public string HeldEventAge { get; }

    /// <summary>
    /// Gets a statement that selects every column a read uses, and no row, so a missing column or right fails.
    /// </summary>
    /// <value>The statement.</value>
    public string Probe { get; }

    /// <summary>
    /// Gets the journal table's name, in the <c>journals</c> schema.
    /// </summary>
    /// <value>The table name.</value>
    public string TableName { get; }

    /// <summary>
    /// Gets the name of the relay's index on the table, <c>&lt;table&gt;_relay_idx</c>.
    /// </summary>
    /// <value>The index name.</value>
    public string IndexName { get; }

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
