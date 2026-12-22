// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Tests;

using System.Diagnostics.Metrics;
using Escendit.Orleans.EventSourcing.Cairn.Journal;
using Escendit.Orleans.EventSourcing.Cairn.Testing.Fakes;
using Escendit.Orleans.EventSourcing.Cairn.Testing.Sales;
using Escendit.Orleans.EventSourcing.Cairn.Tests.Fakes;
using global::Orleans.Hosting;
using global::Orleans.TestingHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

/// <summary>
/// Tests the telemetry of a journal aggregate on a silo, on a journal in memory: why it reads its state, and a command
/// that loses every conflict.
/// </summary>
public class JournaledAggregateTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 22, 10, 0, 0, TimeSpan.Zero);

    /// <summary>
    /// The activation's read is tagged <c>activation</c>; after a lost conflict, the reads that reload the state are
    /// tagged <c>reload</c>, and their replay length includes the rival's event.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenALostConflictWhenTheGrainReloadsThenItsReadsAreTaggedActivationThenReload()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var store = new RivalJournalStore();
        using var logs = new RecordingLoggerProvider();
        await using var cluster = await StartAsync(store, logs, cancellationToken);
        using var capture = Capture(cluster);
        var order = cluster.Client.GetGrain<ISalesOrderGrain>("org-01/order-reload");
        JournalRequestContext.SetActor("app_user", "user-01");
        await order.Place(80.00m, "CHF", cancellationToken);
        store.RivalAppends = 1;

        await order.AddLine("sku-1", 2, cancellationToken);

        Assert.Equal(new SalesOrderSnapshot(3, true, 80.00m, "CHF", 4), await order.GetSnapshot(cancellationToken));
        var reads = capture.Of("cairn.journal.read.events");
        Assert.True(reads.Count >= 2, $"Expected the activation's read and a reload, but got {reads.Count} read(s).");
        Assert.Equal((0d, "activation"), (reads[0].Value, reads[0].Tags["cairn.read.reason"]));
        Assert.All(reads.Skip(1), read => Assert.Equal("reload", read.Tags["cairn.read.reason"]));
        Assert.Contains(reads, read => read.Value == 2);
        Assert.Equal(1, capture.Of("cairn.journal.conflicts").Sum(conflict => conflict.Value));
        Assert.Equal(
            ["appended", "conflict", "appended"],
            capture.Of("cairn.journal.appends").Select(append => append.Tags["cairn.append.outcome"]));
    }

    /// <summary>
    /// A read that fails before the state was first loaded is the activation's, and so is the read Orleans retries it
    /// with: the state isn't loaded until a read succeeds.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenAFirstReadThatFailsWhenOrleansRetriesItThenBothReadsAreTaggedActivation()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var store = new ObservingJournalStore(failingReads: 1);
        using var logs = new RecordingLoggerProvider();
        await using var cluster = await StartAsync(store, logs, cancellationToken);
        using var capture = Capture(cluster);
        var order = cluster.Client.GetGrain<ISalesOrderGrain>("org-01/order-retried");
        JournalRequestContext.SetActor("app_user", "user-01");

        await order.Place(80.00m, "CHF", cancellationToken);

        Assert.Equal(new SalesOrderSnapshot(1, true, 80.00m, "CHF", 0), await order.GetSnapshot(cancellationToken));
        var reads = capture.Of("cairn.journal.read.duration");
        Assert.Equal(2, reads.Count);
        Assert.All(reads, read => Assert.Equal("activation", read.Tags["cairn.read.reason"]));
        Assert.Equal(typeof(TimeoutException).FullName, reads[0].Tags["error.type"]);
        Assert.False(reads[1].Tags.ContainsKey("error.type"));
        var replay = Assert.Single(capture.Of("cairn.journal.read.events"));
        Assert.Equal((0d, "activation"), (replay.Value, replay.Tags["cairn.read.reason"]));
    }

    /// <summary>
    /// A command that loses a conflict on each of its attempts is logged as a warning, with the aggregate type and the
    /// number of attempts, and every lost conflict is counted.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenACommandThatLosesEveryConflictWhenItGivesUpThenLogsAWarning()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var store = new RivalJournalStore();
        using var logs = new RecordingLoggerProvider();
        await using var cluster = await StartAsync(store, logs, cancellationToken);
        using var capture = Capture(cluster);
        JournalRequestContext.SetActor("app_user", "user-01");

        var order = cluster.Client.GetGrain<ISalesOrderGrain>("org-01/order-contended");
        await order.Place(80.00m, "CHF", cancellationToken);
        store.RivalAppends = int.MaxValue;

        await Assert.ThrowsAsync<AggregateConflictException>(() => order.AddLine("sku-1", 2, cancellationToken));

        var warning = Assert.Single(
            logs.Entries,
            entry => entry.Message.Contains("lost a conflict on each", StringComparison.Ordinal));
        Assert.Equal(LogLevel.Warning, warning.Level);
        Assert.Equal(
            "A command on a 'sales.order' aggregate lost a conflict on each of its 2 attempt(s).",
            warning.Message);
        Assert.Equal(2, capture.Of("cairn.journal.conflicts").Sum(conflict => conflict.Value));
    }

    private static TelemetryCapture Capture(InProcessTestCluster cluster) =>
        new(cluster.Silos[0].ServiceProvider.GetRequiredService<IMeterFactory>());

    private static async Task<InProcessTestCluster> StartAsync(
        IJournalStore store,
        RecordingLoggerProvider logs,
        CancellationToken cancellationToken)
    {
        var builder = new InProcessTestClusterBuilder(1);
        builder.ConfigureSilo((_, silo) =>
        {
            silo.AddCustomStorageBasedLogConsistencyProvider(SalesOrderGrain.ProviderName);
            silo.Services
                .AddSingleton(store)
                .AddSingleton<ILoggerProvider>(logs)
                .AddSingleton<TimeProvider>(new FixedTimeProvider(Now))
                .AddSingleton<IJournalEventIdGenerator>(new SequentialJournalEventIdGenerator())
                .AddSingleton<IJournalValidator>(new FakeJournalValidator().Returns())
                .AddJournalAggregate<SalesOrderGrain>(SalesOrderRegistration.Configure);
            silo.AddEventJournal(options =>
            {
                options.Source = "/sales/order-service";
                options.MaxExecuteAttempts = 2;
            });
        });
        var cluster = builder.Build();
        await cluster.DeployAsync(cancellationToken);
        return cluster;
    }
}
