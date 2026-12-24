// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Journal.Applications.RelayUncatalogued;

using Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Migrations.Relay;
using FluentMigrator;

/// <summary>
/// An application's migration: grants the relay's role <c>sales.order</c> and <c>sales.refund</c>, which isn't catalogued.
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
        Create.RelayAccess(Role, "sales.order", "sales.refund");
    }

    /// <inheritdoc />
    public override void Down()
    {
        Delete.RelayAccess(Role);
    }
}
