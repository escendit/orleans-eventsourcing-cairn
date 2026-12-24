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

    /// <summary>
    /// Gets or sets how long a Cairn migration waits for a lock on a journal table before it fails, rather than queue
    /// behind a long transaction while every append waits behind it.
    /// </summary>
    /// <remarks>
    /// The migrations that change every journal table take each table's lock for a moment. A migration that fails on
    /// the timeout changes nothing, and can run again once the transaction holding the lock is done.
    /// </remarks>
    /// <value>
    /// Whole milliseconds, from 1 millisecond to <see cref="int.MaxValue"/> milliseconds. The default is 5 seconds.
    /// </value>
    public TimeSpan LockTimeout { get; set; } = TimeSpan.FromSeconds(5);
}
