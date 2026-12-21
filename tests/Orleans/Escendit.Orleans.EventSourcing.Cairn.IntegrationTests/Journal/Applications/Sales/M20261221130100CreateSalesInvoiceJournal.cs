// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Journal.Applications.Sales;

using Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Migrations.Journal;
using FluentMigrator;

/// <summary>
/// An application's migration: the journal table of <c>sales.invoice</c>, with no role, so nothing is granted.
/// </summary>
[Migration(20261221130100)]
public sealed class M20261221130100CreateSalesInvoiceJournal : Migration
{
    /// <inheritdoc />
    public override void Up() => Create.JournalTable("sales.invoice");

    /// <inheritdoc />
    public override void Down() => Delete.JournalTable("sales.invoice");
}
