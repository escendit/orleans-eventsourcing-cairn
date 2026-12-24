// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Journal.Applications.RelayQuoted;

using Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Migrations.Journal;
using Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Migrations.Relay;
using FluentMigrator;

/// <summary>
/// An application's migration: the journal table of <c>sales.order</c>, granted to a relay role whose name needs quoting.
/// </summary>
[Migration(20261221130000)]
public sealed class M20261221130000GrantRelayAccess : Migration
{
    /// <summary>
    /// The role the relay runs as.
    /// </summary>
    public const string Role = "Quoted'Relay\"Reader";

    /// <inheritdoc />
    public override void Up()
    {
        Create.JournalTable("sales.order");
        Create.RelayAccess(Role);
    }

    /// <inheritdoc />
    public override void Down()
    {
        Delete.RelayAccess(Role);
        Delete.JournalTable("sales.order");
    }
}
