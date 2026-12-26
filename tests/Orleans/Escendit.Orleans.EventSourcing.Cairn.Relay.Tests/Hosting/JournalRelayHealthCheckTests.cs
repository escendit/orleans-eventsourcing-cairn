// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Relay.Tests.Hosting;

using Escendit.Orleans.EventSourcing.Cairn.Relay.Hosting;
using Escendit.Orleans.EventSourcing.Cairn.Relay.Strategies;
using Escendit.Orleans.EventSourcing.Cairn.Relay.Tests.Fakes;
using Escendit.Orleans.EventSourcing.Cairn.Testing.Fakes;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Xunit;

/// <summary>
/// Tests what a relay's health check reports (ADR 0008): its startup checks, and how far behind it is.
/// </summary>
public class JournalRelayHealthCheckTests
{
    private const string Relay = "orders-to-streams";

    // TestEvents records every event one second after this.
    private static readonly DateTimeOffset Recorded = new(2027, 1, 15, 9, 30, 1, TimeSpan.Zero);

    private readonly JournalRelayState _state = new();

    private readonly ManualTimeProvider _time = new(Recorded);

    /// <summary>
    /// Until the startup checks have run, the relay is unhealthy.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenChecksNotRunWhenCheckingThenUnhealthy()
    {
        var result = await CheckAsync(new JournalRelayOptions());

        Assert.Equal(HealthStatus.Unhealthy, result.Status);
        Assert.Contains(Relay, result.Description, StringComparison.Ordinal);
    }

    /// <summary>
    /// When the startup checks found an error, the relay is unhealthy, and the check lists what they found.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenFailedChecksWhenCheckingThenUnhealthyListingThem()
    {
        _state.Validated(JournalRelayValidationStatus.Failed, ["sales.order: no SELECT on journals.sales_order."]);

        var result = await CheckAsync(new JournalRelayOptions());

        Assert.Equal(HealthStatus.Unhealthy, result.Status);
        Assert.Contains("sales.order: no SELECT on journals.sales_order.", result.Description, StringComparison.Ordinal);
    }

    /// <summary>
    /// Checks that passed with warnings leave the relay degraded, listing them.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenWarningsWhenCheckingThenDegradedListingThem()
    {
        _state.Validated(JournalRelayValidationStatus.Passed, ["sales.order: no index sales_order_relay_idx."]);

        var result = await CheckAsync(new JournalRelayOptions());

        Assert.Equal(HealthStatus.Degraded, result.Status);
        Assert.Contains("sales.order: no index sales_order_relay_idx.", result.Description, StringComparison.Ordinal);
    }

    /// <summary>
    /// Checks that passed with nothing to report, and nothing unacknowledged, leave the relay healthy.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenPassedChecksWhenCheckingThenHealthy()
    {
        _state.Validated(JournalRelayValidationStatus.Passed, []);

        var result = await CheckAsync(new JournalRelayOptions());

        Assert.Equal(HealthStatus.Healthy, result.Status);
    }

    /// <summary>
    /// An event read longer ago than the threshold, and not yet acknowledged, such as one whose publish keeps
    /// failing, leaves the relay degraded, naming the partition.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenUnacknowledgedEventOlderThanTheThresholdWhenCheckingThenDegradedNamingThePartition()
    {
        _state.Validated(JournalRelayValidationStatus.Passed, []);
        _state.Read("sales.order", [TestEvents.Create(1), TestEvents.Create(2)]);
        _time.Advance(TimeSpan.FromMinutes(6));

        var result = await CheckAsync(new JournalRelayOptions { LagThreshold = TimeSpan.FromMinutes(5) });

        Assert.Equal(HealthStatus.Degraded, result.Status);
        Assert.Contains("sales.order", result.Description, StringComparison.Ordinal);
    }

    /// <summary>
    /// An unacknowledged event within the threshold leaves the relay healthy.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenUnacknowledgedEventWithinTheThresholdWhenCheckingThenHealthy()
    {
        _state.Validated(JournalRelayValidationStatus.Passed, []);
        _state.Read("sales.order", [TestEvents.Create(1)]);
        _time.Advance(TimeSpan.FromMinutes(4));

        var result = await CheckAsync(new JournalRelayOptions { LagThreshold = TimeSpan.FromMinutes(5) });

        Assert.Equal(HealthStatus.Healthy, result.Status);
    }

    /// <summary>
    /// Once a batch that reaches the end of the partition is acknowledged, the relay has caught up, and its lag is
    /// gone.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenAcknowledgedBatchThatCaughtUpWhenCheckingThenHealthy()
    {
        _state.Validated(JournalRelayValidationStatus.Passed, []);
        var batch = Batch(hasMore: false, TestEvents.Create(1));
        _state.Read("sales.order", batch.Events);
        _time.Advance(TimeSpan.FromMinutes(6));
        _state.Acknowledged("sales.order", batch);

        var result = await CheckAsync(new JournalRelayOptions { LagThreshold = TimeSpan.FromMinutes(5) });

        Assert.Equal(HealthStatus.Healthy, result.Status);
    }

    /// <summary>
    /// A batch acknowledged with more to read leaves the partition behind until the next batch is read, so a probe
    /// between two batches still sees the lag, and names the partition (ADR 0010).
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenAcknowledgedBatchWithMoreToReadWhenCheckingThenDegradedNamingThePartition()
    {
        _state.Validated(JournalRelayValidationStatus.Passed, []);
        var batch = Batch(hasMore: true, TestEvents.Create(1), TestEvents.Create(2));
        _state.Read("sales.order", batch.Events);
        _time.Advance(TimeSpan.FromMinutes(6));
        _state.Acknowledged("sales.order", batch);

        var result = await CheckAsync(new JournalRelayOptions { LagThreshold = TimeSpan.FromMinutes(5) });

        Assert.Equal(HealthStatus.Degraded, result.Status);
        Assert.Contains("sales.order", result.Description, StringComparison.Ordinal);
    }

    /// <summary>
    /// Between two batches, the lag is from the newest event acknowledged, the closest to those still unread.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenAcknowledgedBatchWithMoreToReadWhenCheckingThenTheLagIsFromItsNewestEvent()
    {
        _state.Validated(JournalRelayValidationStatus.Passed, []);
        var batch = Batch(
            hasMore: true,
            TestEvents.Create(1),
            TestEvents.Create(2) with { RecordedAt = Recorded + TimeSpan.FromMinutes(3) });
        _state.Read("sales.order", batch.Events);
        _state.Acknowledged("sales.order", batch);
        var options = new JournalRelayOptions { LagThreshold = TimeSpan.FromMinutes(5) };

        _time.Advance(TimeSpan.FromMinutes(6));
        var withinTheThreshold = await CheckAsync(options);
        _time.Advance(TimeSpan.FromMinutes(3));
        var beyondTheThreshold = await CheckAsync(options);

        Assert.Equal(HealthStatus.Healthy, withinTheThreshold.Status);
        Assert.Equal(HealthStatus.Degraded, beyondTheThreshold.Status);
    }

    /// <summary>
    /// Once the next batch is read, the lag is from its oldest event again, not from the batch acknowledged before.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenBehindPartitionWhenTheNextBatchIsReadThenTheLagIsFromItsOldestEvent()
    {
        _state.Validated(JournalRelayValidationStatus.Passed, []);
        var first = Batch(hasMore: true, TestEvents.Create(1));
        _state.Read("sales.order", first.Events);
        _state.Acknowledged("sales.order", first);
        _state.Read("sales.order", [TestEvents.Create(2) with { RecordedAt = Recorded + TimeSpan.FromMinutes(4) }]);
        _time.Advance(TimeSpan.FromMinutes(6));

        var result = await CheckAsync(new JournalRelayOptions { LagThreshold = TimeSpan.FromMinutes(5) });

        Assert.Equal(HealthStatus.Healthy, result.Status);
    }

    /// <summary>
    /// A partition the instance released isn't its to report, behind or not.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenBehindPartitionReleasedWhenCheckingThenHealthy()
    {
        _state.Validated(JournalRelayValidationStatus.Passed, []);
        var batch = Batch(hasMore: true, TestEvents.Create(1));
        _state.Read("sales.order", batch.Events);
        _state.Acknowledged("sales.order", batch);
        _state.Released("sales.order");
        _time.Advance(TimeSpan.FromMinutes(6));

        var result = await CheckAsync(new JournalRelayOptions { LagThreshold = TimeSpan.FromMinutes(5) });

        Assert.Equal(HealthStatus.Healthy, result.Status);
    }

    /// <summary>
    /// #72: behind a backlog of 10,000 events, all older than the threshold, relayed 100 at a time, every probe
    /// reports the relay as degraded, whether it lands while a batch is published or between two batches, until the
    /// last batch is acknowledged.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenBacklogWhenProbingWhileAndBetweenEveryBatchThenDegradedOnEveryProbeUntilCaughtUp()
    {
        const int BatchSize = 100;
        const int Batches = 100;
        _state.Validated(JournalRelayValidationStatus.Passed, []);
        _time.Advance(TimeSpan.FromSeconds(1));
        var options = new JournalRelayOptions { LagThreshold = TimeSpan.FromMilliseconds(1) };
        List<HealthStatus> statuses = [];

        for (var number = 0; number < Batches; number++)
        {
            var batch = Batch(
                hasMore: number < Batches - 1,
                [.. Enumerable.Range((number * BatchSize) + 1, BatchSize).Select(version => TestEvents.Create(version))]);
            _state.Read("sales.order", batch.Events);
            statuses.Add((await CheckAsync(options)).Status);
            _state.Acknowledged("sales.order", batch);
            statuses.Add((await CheckAsync(options)).Status);
        }

        Assert.Equal(Batches * 2, statuses.Count);
        Assert.All(statuses[..^1], status => Assert.Equal(HealthStatus.Degraded, status));
        Assert.Equal(HealthStatus.Healthy, statuses[^1]);
    }

    /// <summary>
    /// Without a threshold, the lag isn't reported.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenNoThresholdWhenCheckingThenTheLagIsNotReported()
    {
        _state.Validated(JournalRelayValidationStatus.Passed, []);
        _state.Read("sales.order", [TestEvents.Create(1)]);
        _time.Advance(TimeSpan.FromDays(1));

        var result = await CheckAsync(new JournalRelayOptions { LagThreshold = null });

        Assert.Equal(HealthStatus.Healthy, result.Status);
    }

    /// <summary>
    /// A relay that has stopped publishes nothing, so it's unhealthy, whatever its checks found before.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenStoppedRelayWhenCheckingThenUnhealthy()
    {
        _state.Validated(JournalRelayValidationStatus.Passed, []);
        _state.Stopped();

        var result = await CheckAsync(new JournalRelayOptions());

        Assert.Equal(HealthStatus.Unhealthy, result.Status);
        Assert.Contains(Relay, result.Description, StringComparison.Ordinal);
        Assert.Contains("stopped", result.Description, StringComparison.Ordinal);
    }

    /// <summary>
    /// Each relay's check has a name of its own, and the startup and readiness tags.
    /// </summary>
    [Fact]
    public void GivenRelayNameWhenNamingTheCheckThenItCarriesTheName()
    {
        Assert.Equal("cairn-relay:orders-to-streams", JournalRelayHealthCheck.Name(Relay));
        Assert.Equal(["startup", "ready"], JournalRelayHealthCheck.Tags);
    }

    private static RelayBatch Batch(bool hasMore, params RelayedEvent[] events) =>
        new(events, new NumberedPosition(events[^1].AggregateVersion)) { HasMore = hasMore };

    private Task<HealthCheckResult> CheckAsync(JournalRelayOptions options) =>
        new JournalRelayHealthCheck(Relay, _state, options, _time)
            .CheckHealthAsync(new HealthCheckContext(), TestContext.Current.CancellationToken);
}
