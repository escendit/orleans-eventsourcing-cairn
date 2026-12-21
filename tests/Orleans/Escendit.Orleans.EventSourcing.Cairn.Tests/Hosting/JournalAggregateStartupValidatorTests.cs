// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Tests.Hosting;

using Escendit.Orleans.EventSourcing.Cairn.Hosting;
using Escendit.Orleans.EventSourcing.Cairn.Testing.Sales;
using Escendit.Orleans.EventSourcing.Cairn.Tests.Fakes;
using global::Orleans;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

/// <summary>
/// Tests <see cref="JournalAggregateStartupValidator"/>: it runs the checks when the silo starts, and fails the start
/// on a problem.
/// </summary>
public class JournalAggregateStartupValidatorTests
{
    /// <summary>
    /// The validator subscribes once, at <see cref="ServiceLifecycleStage.RuntimeInitialize"/>.
    /// </summary>
    [Fact]
    public void GivenASiloLifecycleWhenParticipatingThenSubscribesAtRuntimeInitialize()
    {
        var lifecycle = new RecordingSiloLifecycle();
        var validator = new JournalAggregateStartupValidator(Services(SalesOrderRegistration.Configure));

        validator.Participate(lifecycle);

        var subscription = Assert.Single(lifecycle.Subscriptions);
        Assert.Equal(ServiceLifecycleStage.RuntimeInitialize, subscription.Stage);
        Assert.Equal(nameof(JournalAggregateStartupValidator), subscription.Name);
    }

    /// <summary>
    /// With complete registrations, the start goes on.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenCompleteRegistrationsWhenStartingThenCompletes()
    {
        var lifecycle = new RecordingSiloLifecycle();
        new JournalAggregateStartupValidator(Services(SalesOrderRegistration.Configure)).Participate(lifecycle);

        await Assert.Single(lifecycle.Subscriptions).Observer.OnStart(TestContext.Current.CancellationToken);
    }

    /// <summary>
    /// With a problem, the start fails, naming the aggregate type and the problem.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenAMissingUpcasterWhenStartingThenThrowsNamingTheAggregateAndProblem()
    {
        var lifecycle = new RecordingSiloLifecycle();
        new JournalAggregateStartupValidator(Services(aggregate => aggregate
            .Event(SalesOrderJson.Default.OrderPlaced, SalesOrderRegistration.PlacedType, SalesOrderRegistration.PlacedSchema)
            .Event(SalesOrderJson.Default.OrderLineAdded, SalesOrderRegistration.LineAddedType, SalesOrderRegistration.LineAddedSchema)))
            .Participate(lifecycle);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => Assert.Single(lifecycle.Subscriptions).Observer.OnStart(TestContext.Current.CancellationToken));

        Assert.Contains("'sales.order'", exception.Message, StringComparison.Ordinal);
        Assert.Contains("no upcaster path from 'com.example.sales.order.placed.v1'", exception.Message, StringComparison.Ordinal);
    }

    private static ServiceProvider Services(Action<JournalAggregateBuilder> configure) =>
        new ServiceCollection().AddJournalAggregate<SalesOrderGrain>(configure).BuildServiceProvider();
}
