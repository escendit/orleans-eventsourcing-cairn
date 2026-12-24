// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Journal.Applications.Colliding.RelayIndexFirst;

using Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Migrations.Journal;
using FluentMigrator;

/// <summary>
/// An application's migration: the journal table of <c>sales.order.relay.idx</c>, <c>sales_order_relay_idx</c>.
/// </summary>
[Migration(20261221130000)]
public sealed class M20261221130000CreateSalesOrderRelayIdxJournal : Migration
{
    /// <inheritdoc />
    public override void Up() => Create.JournalTable("sales.order.relay.idx");

    /// <inheritdoc />
    public override void Down() => Delete.JournalTable("sales.order.relay.idx");
}
