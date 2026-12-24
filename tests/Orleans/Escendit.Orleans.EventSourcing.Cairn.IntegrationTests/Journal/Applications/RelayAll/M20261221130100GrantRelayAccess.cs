// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Journal.Applications.RelayAll;

using Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Migrations.Relay;
using FluentMigrator;

/// <summary>
/// An application's migration: grants the relay's role every catalogued aggregate type, twice, since it can run again.
/// </summary>
[Migration(20261221130100)]
public sealed class M20261221130100GrantRelayAccess : Migration
{
    /// <summary>
    /// The role the relay runs as.
    /// </summary>
    public const string Role = "journal_relay";

    /// <inheritdoc />
    public override void Up()
    {
        Create.RelayAccess(Role);
        Create.RelayAccess(Role);
    }

    /// <inheritdoc />
    public override void Down()
    {
        Delete.RelayAccess(Role);
    }
}
