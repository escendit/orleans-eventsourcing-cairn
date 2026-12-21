// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Journal.Applications.Sales;

using Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Migrations.Journal;
using FluentMigrator;

/// <summary>
/// An application's migration: the journal table of <c>sales.order</c>, granted to the silo's role.
/// </summary>
[Migration(20261221130000)]
public sealed class M20261221130000CreateSalesOrderJournal : Migration
{
    /// <summary>
    /// The role the application's silo runs as.
    /// </summary>
    public const string Role = "journal_writer";

    /// <inheritdoc />
    public override void Up() => Create.JournalTable("sales.order", Role);

    /// <inheritdoc />
    public override void Down() => Delete.JournalTable("sales.order");
}
