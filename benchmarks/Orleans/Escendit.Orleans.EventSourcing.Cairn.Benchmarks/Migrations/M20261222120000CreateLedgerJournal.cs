// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Benchmarks.Migrations;

using Escendit.Orleans.EventSourcing.Cairn.Benchmarks.Ledger;
using Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Migrations.Journal;
using FluentMigrator;

/// <summary>
/// The benchmark application's migration: the journal table of <c>bench.ledger</c>, granted to the silo's role.
/// </summary>
[Migration(20261222120000)]
public sealed class M20261222120000CreateLedgerJournal : Migration
{
    /// <summary>
    /// The role the benchmark silo runs as.
    /// </summary>
    public const string Role = "journal_writer";

    /// <inheritdoc />
    public override void Up() => Create.JournalTable(LedgerRegistration.AggregateType, Role);

    /// <inheritdoc />
    public override void Down() => Delete.JournalTable(LedgerRegistration.AggregateType);
}
