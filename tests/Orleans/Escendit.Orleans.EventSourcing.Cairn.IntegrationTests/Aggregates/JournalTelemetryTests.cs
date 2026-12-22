// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Aggregates;

using System.Text;
using Escendit.Orleans.EventSourcing.Cairn.Journal;
using Escendit.Orleans.EventSourcing.Cairn.Testing.Sales;
using Xunit;

/// <summary>
/// Tests the journal's metrics on a silo: under <c>CustomStorage</c> on PostgreSQL, appends, a replay, and a lost
/// conflict are measured; under <c>LogStorage</c>, the journal isn't used, and nothing is.
/// </summary>
/// <param name="postgres">The PostgreSQL server.</param>
public class JournalTelemetryTests(PostgreSqlContainerFixture postgres)
{
    /// <summary>
    /// Each command's append is counted and timed, and each activation's read records its replay length: none for a
    /// new aggregate, every stored event after a reactivation.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenCommandsAndAReactivationWhenTheyRunOnPostgreSqlThenAppendsAndReplaysAreMeasured()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var silo = await AggregateSilo.StartAsync(
            postgres,
            JournalProvider.CustomStorage,
            "telemetry_replay",
            cancellationToken);
        using var metrics = new SiloMetricsCapture(silo);
        var order = silo.Order("org-01/order-telemetry");
        JournalRequestContext.SetActor("app_user", "user-01");

        await order.Place(80.00m, "CHF", cancellationToken);
        await order.AddLine("sku-1", 2, cancellationToken);
        await order.Deactivate(cancellationToken);
        await order.GetSnapshot(cancellationToken);

        Assert.Equal(
            [(0d, "activation"), (2d, "activation")],
            metrics.Of("cairn.journal.read.events").Select(read => (read.Value, read.Tags["cairn.read.reason"])));
        Assert.Equal(2, metrics.Of("cairn.journal.read.duration").Count);
        Assert.Equal(
            ["appended", "appended"],
            metrics.Of("cairn.journal.appends").Select(append => append.Tags["cairn.append.outcome"]));
        Assert.All(metrics.Of("cairn.journal.append.duration"), duration => Assert.True(duration.Value >= 0));
        Assert.Equal(2, metrics.Of("cairn.journal.append.duration").Count);
        Assert.All(metrics.Measurements, measurement =>
        {
            Assert.Equal(SalesOrderRegistration.AggregateType, measurement.Tags["cairn.aggregate.type"]);
            Assert.DoesNotContain(
                measurement.Tags.Values,
                value => $"{value}".Contains("org-01", StringComparison.Ordinal)
                    || $"{value}".Contains("order-telemetry", StringComparison.Ordinal));
        });
    }

    /// <summary>
    /// A command that loses a conflict to another writer on PostgreSQL is counted as a conflict, and the state it
    /// reloads is read as a reload, with the other writer's event in its replay length.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenAnotherWriterWhenACommandLosesTheConflictOnPostgreSqlThenTheConflictAndTheReloadAreMeasured()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var silo = await AggregateSilo.StartAsync(
            postgres,
            JournalProvider.CustomStorage,
            "telemetry_conflict",
            cancellationToken);
        using var metrics = new SiloMetricsCapture(silo);
        var order = silo.Order("org-01/order-telemetry-conflict");
        JournalRequestContext.SetActor("app_user", "user-01");
        await order.Place(80.00m, "CHF", cancellationToken);
        await silo.Store.AppendAsync(
            AggregateSilo.Stream("order-telemetry-conflict"),
            1,
            [OtherWritersLine()],
            cancellationToken);

        await order.AddLine("sku-1", 2, cancellationToken);

        Assert.Equal(1, metrics.Of("cairn.journal.conflicts").Sum(conflict => conflict.Value));
        Assert.Equal(
            ["appended", "conflict", "appended"],
            metrics.Of("cairn.journal.appends").Select(append => append.Tags["cairn.append.outcome"]));
        var reads = metrics.Of("cairn.journal.read.events");
        Assert.Equal((0d, "activation"), (reads[0].Value, reads[0].Tags["cairn.read.reason"]));
        Assert.NotEmpty(reads.Skip(1));
        Assert.All(reads.Skip(1), read => Assert.Equal("reload", read.Tags["cairn.read.reason"]));
        Assert.Contains(reads, read => read.Value == 2);
    }

    /// <summary>
    /// Under <c>LogStorage</c>, Orleans keeps the log and never calls the journal, so the journal measures nothing.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenLogStorageWhenCommandsRunThenTheJournalMeasuresNothing()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var silo = await AggregateSilo.StartAsync(
            postgres,
            JournalProvider.LogStorage,
            "telemetry_log",
            cancellationToken);
        using var metrics = new SiloMetricsCapture(silo);
        var order = silo.Order("org-01/order-telemetry-log");
        JournalRequestContext.SetActor("app_user", "user-01");

        await order.Place(80.00m, "CHF", cancellationToken);
        await order.AddLine("sku-1", 2, cancellationToken);

        Assert.Equal(new SalesOrderSnapshot(2, true, 80.00m, "CHF", 2), await order.GetSnapshot(cancellationToken));
        Assert.Empty(metrics.Measurements);
    }

    // A line another writer appends, with metadata of its own.
    private static JournalEvent OtherWritersLine() => new()
    {
        Id = Guid.Parse("01940000-0000-7000-b000-000000000951"),
        Source = "/sales/other-writer",
        Type = SalesOrderRegistration.LineAddedType,
        DataContentType = "application/json",
        Data = Encoding.UTF8.GetBytes("""{"sku":"sku-9","quantity":4}"""),
        AuthType = "service_account",
        AuthId = "writer-01",
        OccurredAt = AggregateSilo.StoredNow,
        RaisedAt = AggregateSilo.StoredNow,
    };
}
