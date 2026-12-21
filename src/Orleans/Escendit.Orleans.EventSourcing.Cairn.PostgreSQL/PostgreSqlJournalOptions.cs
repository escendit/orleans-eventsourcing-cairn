// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.PostgreSQL;

/// <summary>
/// Options for the PostgreSQL journal store. They name the <c>NpgsqlDataSource</c> to use, never a connection string
/// or credentials: register the data source in dependency injection yourself.
/// </summary>
public sealed class PostgreSqlJournalOptions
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
