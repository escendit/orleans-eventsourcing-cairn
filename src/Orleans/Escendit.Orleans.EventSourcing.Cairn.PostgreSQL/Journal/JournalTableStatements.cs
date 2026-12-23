// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Journal;

/// <summary>
/// The SQL for one journal table, built once from its aggregate type. The table name is derived and validated by
/// <see cref="JournalTableName"/>, the same way <c>Create.JournalTable</c> derives it, and quoted; every value is a
/// parameter.
/// </summary>
internal sealed class JournalTableStatements
{
    private JournalTableStatements(string tableName)
    {
        // Quoted, although JournalTableName only returns simple identifiers.
        var table = $"{JournalSchema.Name}.\"{tableName}\"";
        var parameters = string.Join(", ", Enumerable.Range(1, JournalColumns.Written.Count).Select(i => $"${i}"));

        TableName = tableName;
        PrimaryKey = JournalTableName.PrimaryKey(tableName);

        // $1 to $3 are organization, aggregate_id, and version. An event goes in only as the stream's first or right
        // after the previous version: an append to a stream that isn't at its expected version inserts no row,
        // which the store reports as a conflict, like a primary key violation.
        Insert =
            $"INSERT INTO {table} ({string.Join(", ", JournalColumns.Written)}) SELECT {parameters} "
            + $"WHERE $3 = 1 OR EXISTS (SELECT 1 FROM {table} "
            + "WHERE organization = $1 AND aggregate_id = $2 AND version = $3 - 1)";
        Read =
            $"SELECT {string.Join(", ", JournalColumns.Read)} FROM {table} "
            + "WHERE organization = $1 AND aggregate_id = $2 ORDER BY version";
        DeleteOrganization = $"DELETE FROM {table} WHERE organization = $1";
        ReadAfter =
            $"SELECT {string.Join(", ", JournalColumns.Read)} FROM {table} "
            + "WHERE organization = $1 AND aggregate_id = $2 AND version > $3 ORDER BY version";

        // The snapshot table has the journal table's name, in the snapshots schema (ADR 0004). Each snapshot
        // statement also reads the journal row at the snapshot's version, by primary key: a snapshot is only read,
        // and only written, at an event that's stored.
        var snapshot = $"{SnapshotSchema.Name}.\"{tableName}\"";
        SnapshotTable = snapshot;

        // $1 and $2 are the stream, $3 and $4 the build's state version and state hash. The data is sent only for a
        // usable snapshot.
        ReadSnapshot =
            "SELECT snapshot.version, "
            + "snapshot.state_version = $3 AND snapshot.state_hash = $4, "
            + "coalesce(journal_event.id = snapshot.event_id, false), "
            + "CASE WHEN snapshot.state_version = $3 AND snapshot.state_hash = $4 "
            + "AND journal_event.id = snapshot.event_id THEN snapshot.data END "
            + $"FROM {snapshot} AS snapshot "
            + $"LEFT JOIN {table} AS journal_event "
            + "ON journal_event.organization = snapshot.organization "
            + "AND journal_event.aggregate_id = snapshot.aggregate_id "
            + "AND journal_event.version = snapshot.version "
            + "WHERE snapshot.organization = $1 AND snapshot.aggregate_id = $2";

        // $1 to $3 are the stream and the version, $4 to $6 the state version, the state hash, and the data. A later
        // snapshot replaces an earlier one, an older one never replaces a later one of the same state, and one of
        // another state replaces any.
        UpsertSnapshot =
            $"INSERT INTO {snapshot} AS snapshot "
            + "(organization, aggregate_id, version, event_id, state_version, state_hash, data) "
            + "SELECT journal_event.organization, journal_event.aggregate_id, journal_event.version, journal_event.id, "
            + "$4, $5, $6 "
            + $"FROM {table} AS journal_event "
            + "WHERE journal_event.organization = $1 AND journal_event.aggregate_id = $2 AND journal_event.version = $3 "
            + "ON CONFLICT (organization, aggregate_id) DO UPDATE "
            + "SET version = excluded.version, event_id = excluded.event_id, state_version = excluded.state_version, "
            + "state_hash = excluded.state_hash, data = excluded.data, recorded_at = now() "
            + "WHERE excluded.state_version <> snapshot.state_version "
            + "OR excluded.state_hash <> snapshot.state_hash "
            + "OR excluded.version > snapshot.version";
        DeleteSnapshotsOfOrganization = $"DELETE FROM {snapshot} WHERE organization = $1";
        SnapshotProbe =
            "SELECT organization, aggregate_id, version, event_id, state_version, state_hash, data, recorded_at "
            + $"FROM {snapshot} LIMIT 0";
        Probe =
            $"SELECT {string.Join(", ", JournalColumns.Written.Concat(JournalColumns.Read).Distinct(StringComparer.Ordinal))} "
            + $"FROM {table} LIMIT 0";
    }

    /// <summary>
    /// Gets the table name, such as <c>sales_order</c>.
    /// </summary>
    /// <value>The table name, unquoted, in the <c>journals</c> schema.</value>
    public string TableName { get; }

    /// <summary>
    /// Gets the name of the table's primary key, <c>&lt;table&gt;_pkey</c>, whose violation is a conflict.
    /// </summary>
    /// <value>The constraint name.</value>
    public string PrimaryKey { get; }

    /// <summary>
    /// Gets the statement that inserts one event, with the parameters in <see cref="JournalColumns.Written"/> order.
    /// </summary>
    /// <value>The statement.</value>
    public string Insert { get; }

    /// <summary>
    /// Gets the statement that reads one aggregate's events in version order, with the organization and the aggregate
    /// id as parameters, returning <see cref="JournalColumns.Read"/>.
    /// </summary>
    /// <value>The statement.</value>
    public string Read { get; }

    /// <summary>
    /// Gets the statement that deletes one organization's events, with the organization as its parameter.
    /// </summary>
    /// <value>The statement.</value>
    public string DeleteOrganization { get; }

    /// <summary>
    /// Gets the statement that selects every column the store writes or reads, each once, and no rows: it fails on a
    /// missing column or a missing <c>SELECT</c> without reading any event.
    /// </summary>
    /// <value>The statement.</value>
    public string Probe { get; }

    /// <summary>
    /// Gets the read of one aggregate's events after a version, in version order: <c>$1</c> organization, <c>$2</c>
    /// aggregate id, <c>$3</c> version.
    /// </summary>
    /// <value>The statement.</value>
    public string ReadAfter { get; }

    /// <summary>
    /// Gets the quoted name of the aggregate type's snapshot table, in the <c>snapshots</c> schema.
    /// </summary>
    /// <value>The table, such as <c>snapshots."sales_order"</c>.</value>
    public string SnapshotTable { get; }

    /// <summary>
    /// Gets the read of one aggregate's snapshot: its version, whether its state is the build's (<c>$3</c> state
    /// version, <c>$4</c> state hash), whether its event is still stored, and its data when both are.
    /// </summary>
    /// <value>The statement.</value>
    public string ReadSnapshot { get; }

    /// <summary>
    /// Gets the snapshot write: <c>$1</c> to <c>$3</c> the stream and version, <c>$4</c> to <c>$6</c> the state version,
    /// state hash, and data.
    /// </summary>
    /// <value>The statement.</value>
    public string UpsertSnapshot { get; }

    /// <summary>
    /// Gets the deletion of one organization's snapshots: <c>$1</c> organization.
    /// </summary>
    /// <value>The statement.</value>
    public string DeleteSnapshotsOfOrganization { get; }

    /// <summary>
    /// Gets a query that selects every snapshot column the store uses, and no rows.
    /// </summary>
    /// <value>The statement.</value>
    public string SnapshotProbe { get; }

    /// <summary>
    /// Builds the statements for an aggregate type's journal table.
    /// </summary>
    /// <param name="aggregateType">The aggregate type, such as <c>sales.order</c>.</param>
    /// <returns>The statements.</returns>
    /// <exception cref="ArgumentException">
    /// The table name derived from <paramref name="aggregateType"/> breaks the rules.
    /// </exception>
    public static JournalTableStatements For(string aggregateType) =>
        new(JournalTableName.FromAggregateType(aggregateType));
}
