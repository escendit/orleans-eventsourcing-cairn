// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Tests.Events;

using Escendit.Orleans.EventSourcing.Cairn.Events;
using Escendit.Orleans.EventSourcing.Cairn.Snapshots;
using Escendit.Orleans.EventSourcing.Cairn.Testing.Sales;
using Escendit.Orleans.EventSourcing.Cairn.Tests.Events.Checked;
using Escendit.Orleans.EventSourcing.Cairn.Tests.Sales;
using Xunit;

/// <summary>
/// Tests <see cref="JournalAggregateCatalog"/>: built only from registrations that pass the checks.
/// </summary>
public class JournalAggregateCatalogTests
{
    /// <summary>
    /// A checked registration gives its grain a registry for its aggregate type.
    /// </summary>
    [Fact]
    public void GivenACompleteRegistrationWhenGettingTheGrainsRegistryThenItIsForItsAggregateType()
    {
        var catalog = JournalAggregateCatalog.Create([SalesOrderRegistrations.Build()]);

        var registry = catalog.GetRegistry(typeof(SalesOrderGrain));

        Assert.Equal(SalesOrderRegistration.AggregateType, registry.AggregateType);
    }

    /// <summary>
    /// Registrations with problems build no catalog; the error lists every problem.
    /// </summary>
    [Fact]
    public void GivenRegistrationsWithProblemsWhenCreatingThenThrowsListingEveryProblem()
    {
        var unmarked = SalesOrderRegistrations.Build<UnmarkedGrain>(SalesOrderRegistration.Configure);
        var widget = SalesOrderRegistrations.Build<WidgetGrain>(aggregate => aggregate
            .WithEvent(WidgetJson.Default.WidgetCreated, "com.example.catalog.widget.created.v1", "https://example.com/w/v1.0.json"));

        var exception = Assert.Throws<InvalidOperationException>(() => JournalAggregateCatalog.Create([unmarked, widget]));

        Assert.Contains("has no [Aggregate]", exception.Message, StringComparison.Ordinal);
        Assert.Contains($"the event type {typeof(WidgetRenamed)} isn't registered", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A grain that wasn't registered has no registry.
    /// </summary>
    [Fact]
    public void GivenAnUnregisteredGrainWhenGettingItsRegistryThenThrowsInvalidOperationException()
    {
        var catalog = JournalAggregateCatalog.Create([SalesOrderRegistrations.Build()]);

        var exception = Assert.Throws<InvalidOperationException>(() => catalog.GetRegistry(typeof(WidgetGrain)));

        Assert.Contains(typeof(WidgetGrain).FullName!, exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A grain without snapshots has no snapshot settings.
    /// </summary>
    [Fact]
    public void GivenAGrainWithoutSnapshotsWhenGettingItsSnapshotsThenThereAreNone()
    {
        var catalog = JournalAggregateCatalog.Create([SalesOrderRegistrations.Build()]);

        Assert.Null(catalog.GetSnapshots(typeof(SalesOrderGrain)));
    }

    /// <summary>
    /// A grain with snapshots gets its settings, with the hash of its state's contract computed when the catalog is
    /// built.
    /// </summary>
    [Fact]
    public void GivenAGrainWithSnapshotsWhenGettingItsSnapshotsThenTheyHoldTheStateHash()
    {
        var catalog = JournalAggregateCatalog.Create(
            [SalesOrderRegistrations.Build(aggregate => SalesOrderRegistration.ConfigureWithSnapshots(aggregate, 5, 3))]);

        var snapshots = catalog.GetSnapshots(typeof(SalesOrderGrain));

        Assert.NotNull(snapshots);
        Assert.Equal(
            (3, 5, StateContractHash.Compute(SalesOrderJson.Default.SalesOrderState)),
            (snapshots.StateVersion, snapshots.Every, snapshots.StateHash));
    }
}
