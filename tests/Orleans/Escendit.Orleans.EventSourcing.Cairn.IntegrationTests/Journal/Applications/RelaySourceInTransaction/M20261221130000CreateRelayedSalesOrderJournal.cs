// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Journal.Applications.RelaySourceInTransaction;

using Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Migrations.Journal;
using Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Migrations.Relay;
using FluentMigrator;

/// <summary>
/// An application's migration: the journal table of <c>sales.order</c>, opted in to the relay in the same migration,
/// in its transaction.
/// </summary>
[Migration(20261221130000)]
public sealed class M20261221130000CreateRelayedSalesOrderJournal : Migration
{
    /// <inheritdoc />
    public override void Up()
    {
        Create.JournalTable("sales.order");
        Create.RelaySource("sales.order");
    }

    /// <inheritdoc />
    public override void Down()
    {
        Delete.RelaySource("sales.order");
        Delete.JournalTable("sales.order");
    }
}
