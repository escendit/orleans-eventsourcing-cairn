// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Benchmarks.Migrations;

using Escendit.Orleans.EventSourcing.Cairn.Benchmarks.Ledger;
using Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Migrations.Relay;
using FluentMigrator;

/// <summary>
/// The benchmark application's opt-in of <c>bench.ledger</c> to the relay: the relay's column and index on its
/// journal table (ADR 0009). The append benchmarks' baseline stops before it, for the table of version 1.
/// </summary>
[Migration(20261225120000)]
public sealed class M20261225120000RelayLedger : Migration
{
    /// <inheritdoc />
    public override void Up() => Create.RelaySource(LedgerRegistration.AggregateType);

    /// <inheritdoc />
    public override void Down() => Delete.RelaySource(LedgerRegistration.AggregateType);
}
