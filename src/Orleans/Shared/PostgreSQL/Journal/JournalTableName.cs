// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Journal;

/// <summary>
/// Derives a journal table's name, and the names of its constraints, from its aggregate type. This is the only way a
/// journal table name is built.
/// </summary>
internal static class JournalTableName
{
    /// <summary>
    /// The longest table name: its longest constraint name, <see cref="VersionCheck"/>, then fits PostgreSQL's
    /// 63-byte identifier limit.
    /// </summary>
    public const int MaxBytes = PostgreSqlIdentifier.MaxBytes - 14; // 14: the length of VersionCheckSuffix.

    /// <summary>
    /// The suffix of a table's primary key, <c>&lt;table&gt;_pkey</c>, for the journal and the snapshot table.
    /// </summary>
    public const string PrimaryKeySuffix = "_pkey";

    /// <summary>
    /// The suffix of a table's check on <c>version</c>, <c>&lt;table&gt;_version_check</c>, for the journal and the
    /// snapshot table.
    /// </summary>
    public const string VersionCheckSuffix = "_version_check";

    /// <summary>
    /// The suffix of the relay's index on a journal table, <c>&lt;table&gt;_relay_idx</c>.
    /// </summary>
    public const string RelayIndexSuffix = "_relay_idx";

    private const string IdUniqueKeySuffix = "_id_key";

    /// <summary>
    /// Returns the table name for an aggregate type: each <c>.</c> becomes <c>_</c>, and the result must match
    /// <c>^[a-z][a-z0-9_]*$</c>, be at most <see cref="MaxBytes"/> bytes long, and not be the name of an object every
    /// journal table shares (<c>aggregates</c>, <c>position</c>, <c>schema_version</c>).
    /// </summary>
    /// <param name="aggregateType">The aggregate type, such as <c>sales.order</c>.</param>
    /// <returns>The table name, such as <c>sales_order</c>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="aggregateType"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">The table name breaks the rules.</exception>
    public static string FromAggregateType(string aggregateType)
    {
        ArgumentNullException.ThrowIfNull(aggregateType);

        var tableName = aggregateType.Replace('.', '_');
        if (!PostgreSqlIdentifier.IsSimple(tableName) || tableName.Length > MaxBytes)
        {
            throw new ArgumentException(
                $"The aggregate type '{aggregateType}' gives the table name '{tableName}', which must match "
                + $"^[a-z][a-z0-9_]*$ and be at most {MaxBytes} bytes long, so its constraint names fit PostgreSQL's "
                + $"{PostgreSqlIdentifier.MaxBytes}-byte limit.",
                nameof(aggregateType));
        }

        if (tableName is JournalSchema.Catalog or JournalSchema.PositionSequence or JournalSchema.SchemaVersionView)
        {
            throw new ArgumentException(
                $"The aggregate type '{aggregateType}' gives the table name '{tableName}', which every journal table "
                + "shares in the journals schema.",
                nameof(aggregateType));
        }

        return tableName;
    }

    /// <summary>
    /// Returns the name of a journal table's primary key, <c>&lt;table&gt;_pkey</c>.
    /// </summary>
    /// <param name="tableName">The table name, from <see cref="FromAggregateType"/>.</param>
    /// <returns>The constraint name.</returns>
    public static string PrimaryKey(string tableName) => tableName + PrimaryKeySuffix;

    /// <summary>
    /// Returns the name of the unique constraint on a journal table's <c>id</c>, <c>&lt;table&gt;_id_key</c>.
    /// </summary>
    /// <param name="tableName">The table name, from <see cref="FromAggregateType"/>.</param>
    /// <returns>The constraint name.</returns>
    public static string IdUniqueKey(string tableName) => tableName + IdUniqueKeySuffix;

    /// <summary>
    /// Returns the name of the check on a journal table's <c>version</c>, <c>&lt;table&gt;_version_check</c>.
    /// </summary>
    /// <param name="tableName">The table name, from <see cref="FromAggregateType"/>.</param>
    /// <returns>The constraint name.</returns>
    public static string VersionCheck(string tableName) => tableName + VersionCheckSuffix;

    /// <summary>
    /// Returns the name of the relay's index on a journal table, <c>&lt;table&gt;_relay_idx</c>, on
    /// <c>(transaction_id, position)</c>, which <c>Create.RelaySource</c> builds (see ADR 0007 and ADR 0009).
    /// </summary>
    /// <param name="tableName">The table name, from <see cref="FromAggregateType"/>.</param>
    /// <returns>The index name.</returns>
    public static string RelayIndex(string tableName) => tableName + RelayIndexSuffix;
}
