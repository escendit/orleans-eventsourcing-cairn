// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Journal.Applications.Stamps;

using Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Journal.Applications.Sales;
using Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Migrations.Journal;
using Escendit.Orleans.EventSourcing.Cairn.Testing.Stamps;
using FluentMigrator;

/// <summary>
/// An application's migration: the journal table of <c>sales.stamped_order</c>, granted to the silo's role.
/// </summary>
[Migration(20261227100000)]
public sealed class M20261227100000CreateStampedOrderJournal : Migration
{
    /// <inheritdoc />
    public override void Up() =>
        Create.JournalTable(StampedOrderRegistration.AggregateType, M20261221130000CreateSalesOrderJournal.Role);

    /// <inheritdoc />
    public override void Down() => Delete.JournalTable(StampedOrderRegistration.AggregateType);
}
