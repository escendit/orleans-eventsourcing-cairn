// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Migrations.Journal;

/// <summary>
/// Derives a journal table's name from its aggregate type. This is the only way a journal table name is built.
/// </summary>
internal static class JournalTableName
{
    /// <summary>
    /// Returns the table name for an aggregate type: each <c>.</c> becomes <c>_</c>, and the result must match
    /// <c>^[a-z][a-z0-9_]*$</c> and fit PostgreSQL's 63-byte identifier limit.
    /// </summary>
    /// <param name="aggregateType">The aggregate type, such as <c>sales.order</c>.</param>
    /// <returns>The table name, such as <c>sales_order</c>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="aggregateType"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">The table name breaks the rules.</exception>
    public static string FromAggregateType(string aggregateType)
    {
        ArgumentNullException.ThrowIfNull(aggregateType);

        var tableName = aggregateType.Replace('.', '_');
        if (!PostgreSqlIdentifier.IsSimple(tableName))
        {
            throw new ArgumentException(
                $"The aggregate type '{aggregateType}' gives the table name '{tableName}', which must match "
                + $"^[a-z][a-z0-9_]*$ and be at most {PostgreSqlIdentifier.MaxBytes} bytes long.",
                nameof(aggregateType));
        }

        return tableName;
    }
}
