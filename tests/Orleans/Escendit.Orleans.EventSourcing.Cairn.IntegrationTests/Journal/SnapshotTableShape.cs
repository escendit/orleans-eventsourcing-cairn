// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Journal;

using Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Migrations;

/// <summary>
/// The shape of a snapshot table, as ADR 0004 decides it, read from PostgreSQL. Cairn's migration and
/// <c>Create.JournalTable</c> both create snapshot tables, and both are checked against this one shape.
/// </summary>
internal static class SnapshotTableShape
{
    /// <summary>
    /// Every column, with its type, nullability, and default, in order.
    /// </summary>
    public const string ExpectedColumns =
        "organization:text:NO:,"
        + "aggregate_id:text:NO:,"
        + "version:integer:NO:,"
        + "event_id:uuid:NO:,"
        + "state_version:integer:NO:,"
        + "state_hash:text:NO:,"
        + "data:json:NO:,"
        + "recorded_at:timestamp with time zone:NO:now()";

    private const string ColumnsQuery =
        """
        SELECT string_agg(
            column_name || ':' || data_type || ':' || is_nullable || ':' || coalesce(column_default, ''),
            ',' ORDER BY ordinal_position)
        FROM information_schema.columns
        WHERE table_schema = 'snapshots' AND table_name = $1
        """;

    private const string ConstraintsQuery =
        """
        SELECT string_agg(conname || ' ' || pg_get_constraintdef(oid), ' | ' ORDER BY contype, conname)
        FROM pg_constraint
        WHERE conrelid = to_regclass('snapshots.' || quote_ident($1)) AND contype <> 'n'
        """;

    /// <summary>
    /// Returns the constraints a snapshot table must have, and no others: the check and the primary key, and no
    /// foreign key.
    /// </summary>
    /// <param name="tableName">The table name, such as <c>sales_order</c>.</param>
    /// <returns>The constraints, as <see cref="ReadConstraintsAsync"/> reads them.</returns>
    public static string ExpectedConstraints(string tableName) =>
        $"{tableName}_version_check CHECK (((version > 0) AND (state_version > 0))) | "
        + $"{tableName}_pkey PRIMARY KEY (organization, aggregate_id)";

    /// <summary>
    /// Reads a snapshot table's columns.
    /// </summary>
    /// <param name="database">The database.</param>
    /// <param name="tableName">The table name.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The columns, or <see langword="null"/> if the table doesn't exist.</returns>
    public static Task<string?> ReadColumnsAsync(
        JournalDatabase database,
        string tableName,
        CancellationToken cancellationToken) =>
        database.ScalarAsync<string>(ColumnsQuery, cancellationToken, tableName);

    /// <summary>
    /// Reads a snapshot table's constraints.
    /// </summary>
    /// <param name="database">The database.</param>
    /// <param name="tableName">The table name.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The constraints, or <see langword="null"/> if the table doesn't exist.</returns>
    public static Task<string?> ReadConstraintsAsync(
        JournalDatabase database,
        string tableName,
        CancellationToken cancellationToken) =>
        database.ScalarAsync<string>(ConstraintsQuery, cancellationToken, tableName);
}
