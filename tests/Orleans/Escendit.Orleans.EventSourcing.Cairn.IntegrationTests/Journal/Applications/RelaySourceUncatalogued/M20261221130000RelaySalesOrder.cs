// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Journal.Applications.RelaySourceUncatalogued;

using Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Migrations.Relay;
using FluentMigrator;

/// <summary>
/// An application's migration: opts <c>sales.order</c> in to the relay without creating its journal table.
/// </summary>
[Migration(20261221130000)]
public sealed class M20261221130000RelaySalesOrder : Migration
{
    /// <inheritdoc />
    public override void Up() => Create.RelaySource("sales.order");

    /// <inheritdoc />
    public override void Down() => Delete.RelaySource("sales.order");
}
