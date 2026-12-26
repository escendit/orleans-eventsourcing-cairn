// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Journal.Applications.RelaySourceOptOut;

using Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Migrations.Relay;
using FluentMigrator;

/// <summary>
/// An application's later migration: opts <c>sales.invoice</c>, relayed already, out of the relay. Rolling it back
/// opts it in again.
/// </summary>
[Migration(20261221130200)]
public sealed class M20261221130200OptSalesInvoiceOut : Migration
{
    /// <inheritdoc />
    public override void Up() => Delete.RelaySource("sales.invoice");

    /// <inheritdoc />
    public override void Down() => Create.RelaySource("sales.invoice");
}
