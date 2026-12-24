// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Migrations;

/// <summary>
/// Puts journal tables back in the shape of version 1, before the relay's column (ADR 0007).
/// </summary>
public static class JournalVersionOne
{
    // Drops transaction_id, with the relay's index on it, from every catalogued table.
    private const string StripRelayColumn =
        """
        DO $$
        DECLARE journal_table text;
        BEGIN
            FOR journal_table IN SELECT table_name FROM journals.aggregates LOOP
                EXECUTE format('ALTER TABLE journals.%I DROP COLUMN IF EXISTS transaction_id', journal_table);
            END LOOP;
        END
        $$;
        """;

    /// <summary>
    /// Drops <c>transaction_id</c> and the relay's index from every catalogued journal table, which
    /// <c>Create.JournalTable</c> now creates them with, as if the tables had been created by version 1.
    /// </summary>
    /// <param name="database">The test's database.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that completes when the tables have the shape of version 1.</returns>
    public static async Task StripRelayColumnAsync(JournalDatabase database, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(database);
        await database.ScalarAsync<object>(StripRelayColumn, cancellationToken);
    }
}
