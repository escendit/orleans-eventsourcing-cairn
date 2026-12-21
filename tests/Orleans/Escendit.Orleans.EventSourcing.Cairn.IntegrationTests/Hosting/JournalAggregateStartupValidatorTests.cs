// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Hosting;

using Escendit.Orleans.EventSourcing.Cairn.Testing.Sales;
using global::Orleans.Hosting;
using global::Orleans.TestingHost;
using Xunit;

/// <summary>
/// Starts a silo on <c>Microsoft.Orleans.TestingHost</c> with journal aggregates registered: a misconfigured silo
/// never becomes active, and a correct one does. No database is involved; the database checks come with #13.
/// </summary>
public class JournalAggregateStartupValidatorTests
{
    /// <summary>
    /// A silo whose <c>sales.order</c> aggregate misses an event and an upcaster fails to start, and the error names
    /// the aggregate type and both problems.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenAnIncompleteRegistrationWhenTheSiloStartsThenTheStartFailsNamingEveryProblem()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var builder = new InProcessTestClusterBuilder(1);
        builder.ConfigureSilo((_, silo) => silo.Services.AddJournalAggregate<SalesOrderGrain>(aggregate => aggregate
            .Event(SalesOrderJson.Default.OrderPlaced, SalesOrderRegistration.PlacedType, SalesOrderRegistration.PlacedSchema)));
        await using var cluster = builder.Build();

        var exception = await Assert.ThrowsAnyAsync<Exception>(() => cluster.DeployAsync(cancellationToken));

        var messages = string.Join(Environment.NewLine, Chain(exception).Select(inner => inner.Message));
        Assert.Contains("'sales.order'", messages, StringComparison.Ordinal);
        Assert.Contains($"the event type {typeof(OrderLineAdded)} isn't registered", messages, StringComparison.Ordinal);
        Assert.Contains("no upcaster path from 'com.example.sales.order.placed.v1'", messages, StringComparison.Ordinal);
    }

    /// <summary>
    /// A silo with a complete registration starts, and its grain activates; here under <c>LogStorage</c>, where the
    /// registry isn't used but the checks still run.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenACompleteRegistrationWhenTheSiloStartsThenTheGrainActivates()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var builder = new InProcessTestClusterBuilder(1);
        builder.ConfigureSilo((_, silo) =>
        {
            silo.AddLogStorageBasedLogConsistencyProvider(SalesOrderGrain.ProviderName);
            silo.AddMemoryGrainStorageAsDefault();
            silo.Services.AddJournalAggregate<SalesOrderGrain>(SalesOrderRegistration.Configure);
        });
        await using var cluster = builder.Build();
        await cluster.DeployAsync(cancellationToken);

        var placed = await cluster.Client.GetGrain<ISalesOrderGrain>("org-01/order-startup").IsPlaced(cancellationToken);

        Assert.False(placed);
    }

    private static IEnumerable<Exception> Chain(Exception exception)
    {
        Stack<Exception> pending = new([exception]);
        while (pending.TryPop(out var current))
        {
            yield return current;
            if (current is AggregateException aggregate)
            {
                foreach (var inner in aggregate.InnerExceptions)
                {
                    pending.Push(inner);
                }
            }
            else if (current.InnerException is { } inner)
            {
                pending.Push(inner);
            }
        }
    }
}
