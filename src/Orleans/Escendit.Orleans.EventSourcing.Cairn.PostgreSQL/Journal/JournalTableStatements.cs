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
