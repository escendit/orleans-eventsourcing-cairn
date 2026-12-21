// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Tests;

using Escendit.Orleans.EventSourcing.Cairn.Events;
using Escendit.Orleans.EventSourcing.Cairn.Hosting;
using Escendit.Orleans.EventSourcing.Cairn.Testing.Sales;
using Escendit.Orleans.EventSourcing.Cairn.Tests.Events.Checked;
using global::Orleans;
using global::Orleans.Runtime;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

/// <summary>
/// Tests <see cref="JournalAggregateServiceCollectionExtensions"/>.
/// </summary>
public class JournalAggregateServiceCollectionExtensionsTests
{
    /// <summary>
    /// The configuration runs once, when the grain is added.
    /// </summary>
    [Fact]
    public void GivenAConfigurationWhenAddingTheAggregateThenItRunsOnce()
    {
        var calls = 0;

        new ServiceCollection().AddJournalAggregate<SalesOrderGrain>(aggregate =>
        {
            calls++;
            SalesOrderRegistration.Configure(aggregate);
        });

        Assert.Equal(1, calls);
    }

    /// <summary>
    /// Two aggregates register the startup validator once, and the catalog holds both.
    /// </summary>
    [Fact]
    public void GivenTwoAggregatesWhenAddingThemThenOneValidatorAndACatalogOfBoth()
    {
        var services = new ServiceCollection()
            .AddJournalAggregate<SalesOrderGrain>(SalesOrderRegistration.Configure)
            .AddJournalAggregate<WidgetGrain>(aggregate => aggregate
                .Event(WidgetJson.Default.WidgetCreated, "com.example.catalog.widget.created.v1", "https://example.com/w/c/v1.0.json")
                .Event(WidgetJson.Default.WidgetRenamed, "com.example.catalog.widget.renamed.v1", "https://example.com/w/r/v1.0.json"));

        using var provider = services.BuildServiceProvider();

        Assert.IsType<JournalAggregateStartupValidator>(Assert.Single(provider.GetServices<ILifecycleParticipant<ISiloLifecycle>>()));
        var catalog = provider.GetRequiredService<JournalAggregateCatalog>();
        Assert.Equal(SalesOrderRegistration.AggregateType, catalog.GetRegistry(typeof(SalesOrderGrain)).AggregateType);
        Assert.Equal("catalog.widget", catalog.GetRegistry(typeof(WidgetGrain)).AggregateType);
    }

    /// <summary>
    /// A null argument throws <see cref="ArgumentNullException"/>, naming it.
    /// </summary>
    [Fact]
    public void GivenNullArgumentsWhenAddingTheAggregateThenThrowsArgumentNullException()
    {
        var services = new ServiceCollection();

        var nullServices = Assert.Throws<ArgumentNullException>(
            () => ((IServiceCollection)null!).AddJournalAggregate<SalesOrderGrain>(SalesOrderRegistration.Configure));
        var nullConfigure = Assert.Throws<ArgumentNullException>(() => services.AddJournalAggregate<SalesOrderGrain>(null!));

        Assert.Equal("services", nullServices.ParamName);
        Assert.Equal("configure", nullConfigure.ParamName);
    }
}
