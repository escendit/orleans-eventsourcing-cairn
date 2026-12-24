// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Relay;

using Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.PostgreSQL;
using Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Relay.Contract;
using Escendit.Orleans.EventSourcing.Cairn.Relay;
using Escendit.Orleans.EventSourcing.Cairn.Relay.Strategies;
using Xunit;

/// <summary>
/// Holds the transaction horizon to the relay strategy contract, on PostgreSQL, as the relay's own role.
/// </summary>
/// <param name="postgres">The PostgreSQL server.</param>
public class TransactionHorizonStrategyContractTests(PostgreSqlContainerFixture postgres) : JournalRelayStrategyContractTests
{
    /// <inheritdoc />
    protected override RelayOrdering ExpectedOrdering => RelayOrdering.PerPartition;

    /// <inheritdoc />
    protected override async Task<IRelayContractJournal> CreateJournalAsync(string name, CancellationToken cancellationToken) =>
        await RelayJournal.CreateAsync(postgres, $"horizon_{name}", cancellationToken);

    /// <inheritdoc />
    protected override void AssertStoredEvent(RelayedEvent relayed, int number)
    {
        ArgumentNullException.ThrowIfNull(relayed);
        var stored = RelayJournal.CreateEvent(number);
        Assert.Equal(stored.Id, relayed.Id);
        Assert.Equal(stored.Source, relayed.Source);
        Assert.Equal(stored.Type, relayed.Type);
        Assert.Equal(stored.DataContentType, relayed.DataContentType);
        Assert.Equal(stored.DataSchema, relayed.DataSchema);
        Assert.Equal(stored.PartitionKey, relayed.PartitionKey);
        Assert.Equal(stored.Data?.ToArray(), relayed.Data?.ToArray());
        Assert.Equal(stored.DataRef, relayed.DataRef);
        Assert.Equal(stored.CorrelationId, relayed.CorrelationId);
        Assert.Equal(stored.CausationId, relayed.CausationId);
        Assert.Equal(stored.TraceParent, relayed.TraceParent);
        Assert.Equal(stored.TraceState, relayed.TraceState);
        Assert.Equal(stored.AuthType, relayed.AuthType);
        Assert.Equal(stored.AuthId, relayed.AuthId);
        Assert.Equal(JournalStoreDatabase.OccurredAt, relayed.Time);
        Assert.Equal(JournalStoreDatabase.RaisedAt, relayed.RaisedAt);
    }
}
