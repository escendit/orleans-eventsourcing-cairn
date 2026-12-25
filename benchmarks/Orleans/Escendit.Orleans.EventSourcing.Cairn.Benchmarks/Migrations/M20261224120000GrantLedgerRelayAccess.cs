// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Benchmarks.Migrations;

using Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Migrations.Relay;
using FluentMigrator;

/// <summary>
/// The benchmark application's grant to the relay's role: the catalog, the checkpoints, and the journal table of
/// <c>bench.ledger</c>, as ADR 0007's rights table says.
/// </summary>
[Migration(20261224120000)]
public sealed class M20261224120000GrantLedgerRelayAccess : Migration
{
    /// <summary>
    /// The role the benchmark relay runs as.
    /// </summary>
    public const string Role = "journal_relay";

    /// <inheritdoc />
    public override void Up() => Create.RelayAccess(Role);

    /// <inheritdoc />
    public override void Down() => Delete.RelayAccess(Role);
}
