// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.PostgreSQL;

/// <summary>
/// Options for erasing organizations from the PostgreSQL journal. They name the <c>NpgsqlDataSource</c> to use, never
/// a connection string or credentials.
/// </summary>
/// <remarks>
/// Erasing deletes, which the silo's role can't. Give the eraser a data source of its own, for a role with
/// <c>DELETE</c> on the journal tables.
/// </remarks>
public sealed class PostgreSqlJournalEraserOptions
{
    /// <summary>
    /// Gets or sets the service key of the <c>NpgsqlDataSource</c> registered as a keyed service.
    /// </summary>
    /// <value>
    /// The key, or <see langword="null"/> (the default) for the unkeyed <c>NpgsqlDataSource</c>. A key must not be
    /// empty or white space.
    /// </value>
    public string? DataSourceKey { get; set; }
}
