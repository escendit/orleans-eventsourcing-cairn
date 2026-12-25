// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Migrations;

/// <summary>
/// Options for running Cairn's own migrations.
/// </summary>
public sealed class JournalMigrationOptions
{
    /// <summary>
    /// Gets or sets the schema of Cairn's version table. It must already exist; Cairn's migrations don't create it.
    /// </summary>
    /// <value>
    /// A name that matches <c>^[a-z][a-z0-9_]*$</c>, other than <c>journals</c>, <c>snapshots</c>, or <c>relays</c>. The default is <c>public</c>.
    /// </value>
    public string VersionTableSchemaName { get; set; } = "public";

    /// <summary>
    /// Gets or sets the name of Cairn's version table, kept apart from the application's own version table.
    /// </summary>
    /// <value>
    /// A name that matches <c>^[a-z][a-z0-9_]*$</c>, at most 51 bytes long, which leaves room for its unique index.
    /// The default is <c>cairn_version_info</c>.
    /// </value>
    public string VersionTableName { get; set; } = "cairn_version_info";
}
