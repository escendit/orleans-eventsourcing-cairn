// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Journal;

/// <summary>
/// The names of the objects every journal table shares. All are simple identifiers, so they need no quoting.
/// </summary>
internal static class JournalSchema
{
    /// <summary>
    /// The schema of the catalog, the sequence, and every journal table.
    /// </summary>
    public const string Name = "journals";

    /// <summary>
    /// The catalog table: one row per journal table, <c>(aggregate_type, table_name, created_at)</c>.
    /// </summary>
    public const string Catalog = "aggregates";

    /// <summary>
    /// The catalog's column that holds the aggregate type, such as <c>sales.order</c>.
    /// </summary>
    public const string AggregateTypeColumn = "aggregate_type";

    /// <summary>
    /// The catalog's column that holds the journal table's name, such as <c>sales_order</c>.
    /// </summary>
    public const string TableNameColumn = "table_name";

    /// <summary>
    /// The <c>bigint</c> sequence every journal table takes <c>position</c> from.
    /// </summary>
    public const string PositionSequence = "position";

    /// <summary>
    /// The view that reports Cairn's schema version, the highest version in Cairn's own version table, to every role
    /// granted a journal table.
    /// </summary>
    public const string SchemaVersionView = "schema_version";

    /// <summary>
    /// The schema version the journal store needs: the version of Cairn's latest migration. A newer schema is fine.
    /// </summary>
    public const long RequiredVersion = 20261224100100;
}
