// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Journal;

using System.Collections.Concurrent;

/// <summary>
/// Builds each aggregate type's <see cref="JournalTableStatements"/> once, and keeps them for the life of the store.
/// </summary>
internal sealed class JournalStatementCache
{
    private readonly ConcurrentDictionary<string, JournalTableStatements> _statements = new(StringComparer.Ordinal);

    /// <summary>
    /// Gets the statements for an aggregate type, building them on first use.
    /// </summary>
    /// <param name="aggregateType">The aggregate type, such as <c>sales.order</c>.</param>
    /// <returns>The statements.</returns>
    /// <exception cref="ArgumentException">
    /// The table name derived from <paramref name="aggregateType"/> breaks the rules.
    /// </exception>
    public JournalTableStatements Get(string aggregateType)
    {
        ArgumentNullException.ThrowIfNull(aggregateType);
        return _statements.GetOrAdd(aggregateType, JournalTableStatements.For);
    }
}
