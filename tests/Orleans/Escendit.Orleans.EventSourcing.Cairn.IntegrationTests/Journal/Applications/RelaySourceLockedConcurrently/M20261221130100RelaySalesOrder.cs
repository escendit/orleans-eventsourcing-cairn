// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Journal.Applications.RelaySourceLockedConcurrently;

using Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Migrations.Relay;
using FluentMigrator;

/// <summary>
/// An application's migration: opts <c>sales.order</c> in to the relay outside a transaction, waiting at most 100
/// milliseconds for each lock on the table, and out again the same way.
/// </summary>
[Migration(20261221130100, TransactionBehavior.None)]
public sealed class M20261221130100RelaySalesOrder : Migration
{
    /// <inheritdoc />
    public override void Up() => Create.RelaySource("sales.order", TimeSpan.FromMilliseconds(100));

    /// <inheritdoc />
    public override void Down() => Delete.RelaySource("sales.order", TimeSpan.FromMilliseconds(100));
}
