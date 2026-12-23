// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Journal;

/// <summary>
/// The schema of the snapshot tables: one per aggregate type, with the same name as its journal table, such as
/// <c>snapshots.sales_order</c> next to <c>journals.sales_order</c> (see ADR 0004). A simple identifier, so it needs
/// no quoting.
/// </summary>
internal static class SnapshotSchema
{
    /// <summary>
    /// The schema's name. Cairn creates it, and never shares it with tables it doesn't own.
    /// </summary>
    public const string Name = "snapshots";
}
