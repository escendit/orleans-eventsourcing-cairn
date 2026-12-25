// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Relay.Tests.Hosting;

using Escendit.Orleans.EventSourcing.Cairn.Relay.Hosting;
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
    /// Once the batch is acknowledged, its lag is gone.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenAcknowledgedBatchWhenCheckingThenHealthy()
    {
        _state.Validated(JournalRelayValidationStatus.Passed, []);
        _state.Read("sales.order", [TestEvents.Create(1)]);
        _time.Advance(TimeSpan.FromMinutes(6));
        _state.Acknowledged("sales.order");

        var result = await CheckAsync(new JournalRelayOptions { LagThreshold = TimeSpan.FromMinutes(5) });

        Assert.Equal(HealthStatus.Healthy, result.Status);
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

    private Task<HealthCheckResult> CheckAsync(JournalRelayOptions options) =>
        new JournalRelayHealthCheck(Relay, _state, options, _time)
            .CheckHealthAsync(new HealthCheckContext(), TestContext.Current.CancellationToken);
}
