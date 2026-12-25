// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Journal.Applications.RelayAddedLater;

using Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Migrations.Journal;
using Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Migrations.Relay;
using FluentMigrator;

/// <summary>
/// An application's migration: a later one: the journal table of <c>sales.invoice</c>, opted in to the
/// relay.
/// </summary>
[Migration(20261221130100)]
public sealed class M20261221130100CreateRelayedSalesInvoiceJournal : Migration
{
    /// <inheritdoc />
    public override void Up()
    {
        Create.JournalTable("sales.invoice");
        Create.RelaySource("sales.invoice");
    }

    /// <inheritdoc />
    public override void Down()
    {
        Delete.RelaySource("sales.invoice");
        Delete.JournalTable("sales.invoice");
    }
}
