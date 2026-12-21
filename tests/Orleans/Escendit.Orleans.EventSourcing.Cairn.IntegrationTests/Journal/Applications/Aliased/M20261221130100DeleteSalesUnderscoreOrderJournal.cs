// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Journal.Applications.Aliased;

using Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Migrations.Journal;
using FluentMigrator;

/// <summary>
/// An application's mistaken migration: it deletes <c>sales_order</c>, which derives the same table name as
/// <c>sales.order</c> but isn't in the catalog. It must fail and leave <c>sales.order</c>'s table alone.
/// </summary>
[Migration(20261221130100)]
public sealed class M20261221130100DeleteSalesUnderscoreOrderJournal : Migration
{
    /// <inheritdoc />
    public override void Up() => Delete.JournalTable("sales_order");

    /// <inheritdoc />
    public override void Down() => Create.JournalTable("sales_order");
}
