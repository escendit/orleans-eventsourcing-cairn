// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Journal.Applications.RelaySourceConcurrently;

using Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Migrations.Relay;
using FluentMigrator;

/// <summary>
/// An application's migration: opts <c>sales.order</c> in to the relay later, outside a transaction, so its index is
/// built concurrently.
/// </summary>
[Migration(20261221130100, TransactionBehavior.None)]
public sealed class M20261221130100RelaySalesOrder : Migration
{
    /// <inheritdoc />
    public override void Up() => Create.RelaySource("sales.order");

    /// <inheritdoc />
    public override void Down() => Delete.RelaySource("sales.order");
}
