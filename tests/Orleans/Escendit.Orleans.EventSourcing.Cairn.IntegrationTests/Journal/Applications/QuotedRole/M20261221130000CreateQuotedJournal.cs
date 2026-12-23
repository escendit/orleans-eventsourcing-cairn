// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Journal.Applications.QuotedRole;

using Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Migrations.Journal;
using FluentMigrator;

/// <summary>
/// An application's migration: the journal table of <c>sales.quote</c>, granted to a role whose name needs quoting.
/// </summary>
[Migration(20261221130000)]
public sealed class M20261221130000CreateQuotedJournal : Migration
{
    /// <summary>
    /// The role the application's silo runs as: uppercase, with a single and a double quote.
    /// </summary>
    public const string Role = "Quoted'Silo\"Writer";

    /// <inheritdoc />
    public override void Up() => Create.JournalTable("sales.quote", Role);

    /// <inheritdoc />
    public override void Down() => Delete.JournalTable("sales.quote");
}
