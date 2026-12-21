// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Journal.Applications.Colliding.TableFirst;

using Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Migrations.Journal;
using FluentMigrator;

/// <summary>
/// An application's migration: the journal table of <c>sales.order.pkey</c>. <c>sales.order.pkey</c> gets the table
/// <c>sales_order_pkey</c>, the name of <c>sales.order</c>'s primary key, so the second of the two can't be created.
/// </summary>
[Migration(20261221130100)]
public sealed class M20261221130100CreateSalesOrderPkeyJournal : Migration
{
    /// <inheritdoc />
    public override void Up() => Create.JournalTable("sales.order.pkey");

    /// <inheritdoc />
    public override void Down() => Delete.JournalTable("sales.order.pkey");
}
