// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Journal;

/// <summary>
/// The columns of a journal table that the store writes and reads, in one place so that the statements and the
/// parameters agree. <c>position</c> and <c>recorded_at</c> come from the database, and <c>position</c> is never read.
/// </summary>
internal static class JournalColumns
{
    // The event's own columns, written and read the same way. Order matters: it's the parameter and ordinal order.
    private static readonly string[] Stored =
    [
        "id",
        "source",
        "type",
        "datacontenttype",
        "dataschema",
        "partitionkey",
        "data",
        "dataref",
        "correlationid",
        "causationid",
        "traceparent",
        "tracestate",
        "authtype",
        "authid",
        "occurred_at",
        "raised_at",
    ];

    /// <summary>
    /// Gets the columns an append writes, in parameter order.
    /// </summary>
    /// <value>The column names.</value>
    public static IReadOnlyList<string> Written { get; } = ["organization", "aggregate_id", "version", .. Stored];

    /// <summary>
    /// Gets the columns a read returns, in ordinal order.
    /// </summary>
    /// <value>The column names.</value>
    public static IReadOnlyList<string> Read { get; } = ["version", .. Stored, "recorded_at"];
}
