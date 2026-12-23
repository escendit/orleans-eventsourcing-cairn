// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Migrations.Journal;

using Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Journal;

/// <summary>
/// The one statement that creates a snapshot table, in the shape of ADR 0004. Cairn's migration and
/// <c>Create.JournalTable</c> both run it, through <c>format()</c>, so every snapshot table has the same shape.
/// </summary>
/// <remarks>
/// When the shape changes, a Cairn migration changes every snapshot table in the catalog, and a new statement
/// replaces this one in the same pull request; a merged migration must never see a different shape.
/// </remarks>
internal static class SnapshotTable
{
    /// <summary>
    /// The <c>format()</c> string: <c>%1$I</c> is the table name, <c>%2$I</c> its primary key, and <c>%3$I</c> its
    /// check. Every column is <c>NOT NULL</c>; there's no foreign key to the journal table. It holds no quote, so it
    /// can be nested in a quoted string.
    /// </summary>
    public const string CreateStatement =
        $"CREATE TABLE {SnapshotSchema.Name}.%1$I ("
        + "organization text NOT NULL, aggregate_id text NOT NULL, version integer NOT NULL, "
        + "event_id uuid NOT NULL, state_version integer NOT NULL, state_hash text NOT NULL, data json NOT NULL, "
        + "recorded_at timestamptz NOT NULL DEFAULT now(), "
        + "CONSTRAINT %2$I PRIMARY KEY (organization, aggregate_id), "
        + "CONSTRAINT %3$I CHECK (version > 0 AND state_version > 0))";

    /// <summary>
    /// The rights the silo's role gets on a snapshot table: it reads, writes, and replaces snapshots, and never
    /// deletes them.
    /// </summary>
    public const string SiloPrivileges = "SELECT, INSERT, UPDATE";
}
