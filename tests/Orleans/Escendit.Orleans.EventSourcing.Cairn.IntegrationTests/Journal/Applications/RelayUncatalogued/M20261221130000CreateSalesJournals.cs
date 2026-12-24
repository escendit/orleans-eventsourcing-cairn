// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Journal.Applications.RelayUncatalogued;

using Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Migrations.Journal;
using FluentMigrator;

/// <summary>
/// An application's migration: the journal tables of <c>sales.order</c> and <c>sales.invoice</c>.
/// </summary>
[Migration(20261221130000)]
public sealed class M20261221130000CreateSalesJournals : Migration
{
    /// <inheritdoc />
    public override void Up()
    {
        Create.JournalTable("sales.order");
        Create.JournalTable("sales.invoice");
    }

    /// <inheritdoc />
    public override void Down()
    {
        Delete.JournalTable("sales.invoice");
        Delete.JournalTable("sales.order");
    }
}
