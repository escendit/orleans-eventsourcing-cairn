// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Relay.PostgreSQL.TransactionHorizon;

/// <summary>
/// An aggregate type's row in the catalog, as the relay reads it.
/// </summary>
/// <param name="TableName">The journal table the catalog names.</param>
/// <param name="Exists">Whether the table exists.</param>
/// <param name="HasRelaySchema">
/// Whether the table has the relay's column, which <c>Create.RelaySource</c> adds (see ADR 0009). The relay reads only
/// a table that has it, or one that's gone, which its startup checks report.
/// </param>
internal readonly record struct CataloguedTable(string TableName, bool Exists, bool HasRelaySchema)
{
    /// <summary>
    /// Gets a value indicating whether the table exists without the relay's column: an aggregate type that hasn't been
    /// opted in to the relay.
    /// </summary>
    /// <value><see langword="true"/> if the relay doesn't read it.</value>
    public bool IsNotOptedIn => Exists && !HasRelaySchema;
}
