// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Journal.Applications.RelaySourceInvoice;

using Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Migrations.Relay;
using FluentMigrator;

/// <summary>
/// An application's later migration: opts <c>sales.invoice</c>, catalogued already, in to the relay.
/// </summary>
[Migration(20261221130200)]
public sealed class M20261221130200RelaySalesInvoice : Migration
{
    /// <inheritdoc />
    public override void Up() => Create.RelaySource("sales.invoice");

    /// <inheritdoc />
    public override void Down() => Delete.RelaySource("sales.invoice");
}
