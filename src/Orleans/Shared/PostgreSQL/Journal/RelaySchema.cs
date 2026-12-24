// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Journal;

/// <summary>
/// The names of the objects the relay's transaction horizon needs (see ADR 0007): the column every journal table
/// gets, its index, and the <c>relays</c> schema with the checkpoints. All are simple identifiers, so they need no
/// quoting.
/// </summary>
internal static class RelaySchema
{
    /// <summary>
    /// The schema of the relay's checkpoints. Cairn creates it, and never shares it with tables it doesn't own.
    /// </summary>
    public const string Name = "relays";

    /// <summary>
    /// The checkpoint table: one row per relay and aggregate type,
    /// <c>(relay, aggregate_type, transaction_id, position, updated_at)</c>.
    /// </summary>
    public const string Checkpoints = "checkpoints";

    /// <summary>
    /// The column every journal table gets: the id of the transaction that inserted the row,
    /// <c>xid8 NOT NULL DEFAULT pg_current_xact_id()</c>. The silo never writes or reads it.
    /// </summary>
    public const string TransactionIdColumn = "transaction_id";

    /// <summary>
    /// The definition of <see cref="TransactionIdColumn"/>, as Cairn's migration and <c>Create.JournalTable</c> add it.
    /// </summary>
    public const string TransactionIdDefinition = "xid8 NOT NULL DEFAULT pg_current_xact_id()";

    /// <summary>
    /// The schema version the relay needs: the version of Cairn's migration that builds the relay's index on every
    /// journal table. A newer schema is fine.
    /// </summary>
    public const long RequiredVersion = 20261224100100;
}
