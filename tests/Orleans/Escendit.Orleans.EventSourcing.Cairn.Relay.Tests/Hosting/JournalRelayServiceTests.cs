// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Relay.Tests.Hosting;

using Escendit.Orleans.EventSourcing.Cairn.Relay.Hosting;
using Escendit.Orleans.EventSourcing.Cairn.Relay.Strategies;
using Escendit.Orleans.EventSourcing.Cairn.Relay.Tests.Fakes;
using Escendit.Orleans.EventSourcing.Cairn.Testing.Fakes;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

/// <summary>
/// Tests the relay loop against fake strategies of both shapes, a polled one and a pushed one: it publishes each
/// batch, acknowledges it only after, retries a failed publish with capped backoff, and claims again a partition it
/// lost or couldn't claim.
/// </summary>
public sealed class JournalRelayServiceTests : IDisposable
{
    // Each wait has a length of its own, so a test can tell which timer the relay armed.
    private static readonly TimeSpan ClaimInterval = TimeSpan.FromHours(1);

    private static readonly TimeSpan PollDelay = TimeSpan.FromSeconds(1);

    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(10);

    private static readonly TimeSpan MaxRetryDelay = TimeSpan.FromSeconds(25);

    private static readonly TimeSpan ValidationRetryInterval = TimeSpan.FromMinutes(30);

    private readonly RelayLog _log = new();

    private readonly JournalRelayState _state = new();

    private readonly ManualTimeProvider _time = new(new DateTimeOffset(2027, 1, 15, 9, 30, 0, TimeSpan.Zero));

    private readonly RelayTelemetryCapture _telemetry;

    /// <summary>
    /// Initializes a new instance of the <see cref="JournalRelayServiceTests"/> class.
    /// </summary>
    public JournalRelayServiceTests() => _telemetry = new RelayTelemetryCapture(_time);

    /// <inheritdoc />
    public void Dispose() => _telemetry.Dispose();

    /// <summary>
    /// A polled claim's batches are each published, then acknowledged, in order.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenPolledClaimWhenRelayingThenPublishesEachBatchBeforeAcknowledgingIt()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var events = new[] { TestEvents.Create(1), TestEvents.Create(2), TestEvents.Create(3) };
        await using var claim = new PolledRelayClaim("one", _log, _time, PollDelay, events);
        var strategy = new FakeRelayStrategy(_log).ThenClaim(claim);
        using var service = CreateService(strategy, new RecordingPublisher(_log));

        await service.StartAsync(cancellationToken);
        await _log.WaitForAsync("ack:one:3", cancellationToken);
        await service.StopAsync(cancellationToken);

        Assert.Equal(
            [
                "validate", "partitions", "claim:sales.order",
                "publish:sales.order:1,2", "ack:one:2", "publish:sales.order:3", "ack:one:3", "dispose:one",
            ],
            _log.Entries);
    }

    /// <summary>
    /// A pushed claim's batches are each published, then acknowledged, as they arrive.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenPushedClaimWhenRelayingThenPublishesEachBatchBeforeAcknowledgingIt()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var claim = new PushedRelayClaim("one", _log);
        using var service = CreateService(new FakeRelayStrategy(_log).ThenClaim(claim), new RecordingPublisher(_log));

        await service.StartAsync(cancellationToken);
        claim.Push(TestEvents.Create(1));
        await _log.WaitForAsync("ack:one:1", cancellationToken);
        claim.Push(TestEvents.Create(2), TestEvents.Create(3));
        await _log.WaitForAsync("ack:one:3", cancellationToken);
        await service.StopAsync(cancellationToken);

        Assert.Equal(
            [
                "validate", "partitions", "claim:sales.order",
                "publish:sales.order:1", "ack:one:1", "publish:sales.order:2,3", "ack:one:3", "dispose:one",
            ],
            _log.Entries);
    }

    /// <summary>
    /// A batch of several aggregate types is published one aggregate type at a time, in order, and acknowledged once.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenBatchOfSeveralAggregateTypesWhenRelayingThenPublishesEachInOrder()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var claim = new PushedRelayClaim("one", _log);
        using var service = CreateService(new FakeRelayStrategy(_log).ThenClaim(claim), new RecordingPublisher(_log));

        await service.StartAsync(cancellationToken);
        claim.Push(
            TestEvents.Create(1),
            TestEvents.Create(2),
            TestEvents.Create(3, "sales.invoice"),
            TestEvents.Create(4));
        await _log.WaitForAsync("ack:one:4", cancellationToken);
        await service.StopAsync(cancellationToken);

        Assert.Equal(
            ["publish:sales.order:1,2", "publish:sales.invoice:3", "publish:sales.order:4", "ack:one:4"],
            _log.Entries.Where(entry => entry.StartsWith("publish", StringComparison.Ordinal) || entry.StartsWith("ack", StringComparison.Ordinal)));
    }

    /// <summary>
    /// A publish that fails is retried, the same batch, after 10, 20, then 25 seconds, the cap, and the batch is
    /// acknowledged only once a publish succeeds.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenFailingPublisherWhenRelayingThenRetriesTheBatchWithCappedBackoffBeforeAcknowledgingIt()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var claim = new PushedRelayClaim("one", _log);
        using var service = CreateService(new FakeRelayStrategy(_log).ThenClaim(claim), new RecordingPublisher(_log, failures: 3));

        await service.StartAsync(cancellationToken);
        claim.Push(TestEvents.Create(1));
        foreach (var delay in new[] { RetryDelay, RetryDelay * 2, MaxRetryDelay })
        {
            await WaitForTimerAsync(delay, cancellationToken);
            Assert.DoesNotContain("ack:one:1", _log.Entries);
            _time.Advance(delay);
        }

        await _log.WaitForAsync("ack:one:1", cancellationToken);
        await service.StopAsync(cancellationToken);

        Assert.Equal(
            [
                "publish:sales.order:1:failed", "publish:sales.order:1:failed", "publish:sales.order:1:failed",
                "publish:sales.order:1", "ack:one:1",
            ],
            _log.Entries.Where(entry => entry.StartsWith("publish", StringComparison.Ordinal) || entry.StartsWith("ack", StringComparison.Ordinal)));
        Assert.Equal(
            [RetryDelay, RetryDelay * 2, MaxRetryDelay],
            _time.Scheduled.Where(due => due != ClaimInterval));
    }

    /// <summary>
    /// A lost claim stops its partition and is released; the next claim cycle claims the partition again, and relays
    /// from the new claim.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenLostClaimWhenTheNextCycleComesThenClaimsThePartitionAgain()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var first = new PushedRelayClaim("one", _log);
        await using var second = new PushedRelayClaim("two", _log);
        var strategy = new FakeRelayStrategy(_log).ThenClaim(first).ThenClaim(second);
        using var service = CreateService(strategy, new RecordingPublisher(_log));
        await service.StartAsync(cancellationToken);
        first.Push(TestEvents.Create(1));
        await _log.WaitForAsync("ack:one:1", cancellationToken);

        first.Lose();
        await _log.WaitForAsync("dispose:one", cancellationToken);
        await WaitForTimerAsync(ClaimInterval, cancellationToken);
        _time.Advance(ClaimInterval);
        await _log.WaitForAsync("claim:sales.order", 2, cancellationToken);
        second.Push(TestEvents.Create(2));
        await _log.WaitForAsync("ack:two:2", cancellationToken);
        await service.StopAsync(cancellationToken);

        Assert.Equal(
            ["publish:sales.order:1", "ack:one:1", "dispose:one", "publish:sales.order:2", "ack:two:2", "dispose:two"],
            _log.Entries.Where(entry => !entry.StartsWith("claim", StringComparison.Ordinal) && entry is not "partitions" and not "validate"));
    }

    /// <summary>
    /// A partition another instance holds is tried again on the next claim cycle, and relayed once claimed.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenPartitionHeldElsewhereWhenTheNextCycleComesThenClaimsIt()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var claim = new PushedRelayClaim("one", _log);
        using var service = CreateService(new FakeRelayStrategy(_log).ThenClaim(null).ThenClaim(claim), new RecordingPublisher(_log));
        await service.StartAsync(cancellationToken);
        await _log.WaitForAsync("claim:sales.order:held", cancellationToken);

        await WaitForTimerAsync(ClaimInterval, cancellationToken);
        _time.Advance(ClaimInterval);
        await _log.WaitForAsync("claim:sales.order", cancellationToken);
        claim.Push(TestEvents.Create(1));
        await _log.WaitForAsync("ack:one:1", cancellationToken);
        await service.StopAsync(cancellationToken);

        Assert.Equal(
            ["validate", "partitions", "claim:sales.order:held", "partitions", "claim:sales.order"],
            _log.Entries.Take(5));
    }

    /// <summary>
    /// While the strategy's startup checks find an error, the relay lists, claims, and publishes nothing; it checks
    /// again after the interval, and relays once they pass. A warning doesn't stop it.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenErrorFindingWhenStartingThenRelaysNothingUntilTheChecksPass()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var claim = new PushedRelayClaim("one", _log);
        var strategy = new FakeRelayStrategy(_log)
            .ThenFind(new RelayValidationFinding("sales.order", RelayFindingSeverity.Error, "No SELECT on journals.sales_order."))
            .ThenFind(new RelayValidationFinding("sales.order", RelayFindingSeverity.Warning, "No index sales_order_relay_idx."))
            .ThenClaim(claim);
        using var service = CreateService(strategy, new RecordingPublisher(_log));
        await service.StartAsync(cancellationToken);

        await WaitForTimerAsync(ValidationRetryInterval, cancellationToken);
        Assert.Equal(["validate"], _log.Entries);
        _time.Advance(ValidationRetryInterval);
        await _log.WaitForAsync("claim:sales.order", cancellationToken);
        claim.Push(TestEvents.Create(1));
        await _log.WaitForAsync("ack:one:1", cancellationToken);
        await service.StopAsync(cancellationToken);

        Assert.Equal(["validate", "validate", "partitions", "claim:sales.order"], _log.Entries.Take(4));
    }

    /// <summary>
    /// A published batch is one span and one publish of its aggregate type, with its size, its events, and each
    /// event's lag from its <c>recorded_at</c> to the publish, tagged with the relay's name and the aggregate type only.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenPublishedBatchWhenRelayingThenTracesAndMeasuresIt()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var claim = new PushedRelayClaim("one", _log);
        using var service = CreateService(new FakeRelayStrategy(_log).ThenClaim(claim), new RecordingPublisher(_log));
        await service.StartAsync(cancellationToken);
        await _log.WaitForAsync("claim:sales.order", cancellationToken);

        // TestEvents records each event at 09:30:01; the publish is at 09:30:10.
        _time.Advance(TimeSpan.FromSeconds(10));
        claim.Push(TestEvents.Create(1), TestEvents.Create(2));
        await _log.WaitForAsync("ack:one:2", cancellationToken);
        await service.StopAsync(cancellationToken);

        Dictionary<string, object?> expected = new()
        {
            ["cairn.relay.name"] = "orders-to-streams",
            ["cairn.aggregate.type"] = "sales.order",
        };
        var publish = Assert.Single(_telemetry.Measurements("cairn.relay.publishes"));
        Assert.Equal(1, publish.Value);
        Assert.Equal(new Dictionary<string, object?>(expected) { ["cairn.relay.publish.outcome"] = "published" }, publish.Tags);
        Assert.Equal(new Dictionary<string, object?>(expected) { ["cairn.relay.publish.outcome"] = "published" }, Assert.Single(_telemetry.Measurements("cairn.relay.publish.duration")).Tags);
        var batch = Assert.Single(_telemetry.Measurements("cairn.relay.batch.events"));
        Assert.Equal(2, batch.Value);
        Assert.Equal(expected, batch.Tags);
        Assert.Equal(2, Assert.Single(_telemetry.Measurements("cairn.relay.events")).Value);
        Assert.Equal([9.0, 9.0], _telemetry.Measurements("cairn.relay.lag").Select(lag => lag.Value));
        Assert.All(_telemetry.Measurements("cairn.relay.lag"), lag => Assert.Equal(expected, lag.Tags));
        Assert.Empty(_telemetry.Measurements("cairn.relay.retries"));

        var span = Assert.Single(_telemetry.Activities, activity => activity.OperationName == "cairn.relay.publish");
        Assert.Equal(System.Diagnostics.ActivityKind.Producer, span.Kind);
        Assert.Equal("orders-to-streams", span.GetTagItem("cairn.relay.name"));
        Assert.Equal("sales.order", span.GetTagItem("cairn.aggregate.type"));
        Assert.Equal(2, span.GetTagItem("cairn.event.count"));
        Assert.Equal("published", span.GetTagItem("cairn.relay.publish.outcome"));
        Assert.Equal(System.Diagnostics.ActivityStatusCode.Unset, span.Status);
    }

    /// <summary>
    /// Each failed attempt is a failed publish and an error span, named by the exception's type, never its message;
    /// each try after one is a retry.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenFailingPublisherWhenRelayingThenCountsEachFailureAndRetry()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var claim = new PushedRelayClaim("one", _log);
        using var service = CreateService(new FakeRelayStrategy(_log).ThenClaim(claim), new RecordingPublisher(_log, failures: 2));

        await service.StartAsync(cancellationToken);
        claim.Push(TestEvents.Create(1));
        foreach (var delay in new[] { RetryDelay, RetryDelay * 2 })
        {
            await WaitForTimerAsync(delay, cancellationToken);
            _time.Advance(delay);
        }

        await _log.WaitForAsync("ack:one:1", cancellationToken);
        await service.StopAsync(cancellationToken);

        Assert.Equal(
            ["failed", "failed", "published"],
            _telemetry.Measurements("cairn.relay.publishes").Select(publish => publish.Tags["cairn.relay.publish.outcome"]));
        Assert.All(
            _telemetry.Measurements("cairn.relay.publishes").Take(2),
            publish => Assert.Equal(typeof(InvalidOperationException).FullName, publish.Tags["error.type"]));
        Assert.Equal([1.0, 1.0], _telemetry.Measurements("cairn.relay.retries").Select(retry => retry.Value));
        var failed = _telemetry.Activities.Where(activity => activity.Status == System.Diagnostics.ActivityStatusCode.Error).ToList();
        Assert.Equal(2, failed.Count);
        Assert.All(failed, activity =>
        {
            Assert.Equal(typeof(InvalidOperationException).FullName, activity.StatusDescription);
            Assert.Equal(typeof(InvalidOperationException).FullName, activity.GetTagItem("error.type"));
        });
    }

    /// <summary>
    /// The relay's state, which its health check reports, is pending until the startup checks have run, failed with
    /// their findings while they find an error, and passed with the warnings once they pass.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenErrorFindingWhenStartingThenTheStateReportsItUntilTheChecksPass()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var claim = new PushedRelayClaim("one", _log);
        var strategy = new FakeRelayStrategy(_log)
            .ThenFind(new RelayValidationFinding("sales.order", RelayFindingSeverity.Error, "No SELECT on journals.sales_order."))
            .ThenFind(new RelayValidationFinding("sales.order", RelayFindingSeverity.Warning, "No index sales_order_relay_idx."))
            .ThenClaim(claim);
        using var service = CreateService(strategy, new RecordingPublisher(_log));
        Assert.Equal(JournalRelayValidationStatus.Pending, _state.ValidationStatus);
        await service.StartAsync(cancellationToken);

        await WaitForTimerAsync(ValidationRetryInterval, cancellationToken);
        Assert.Equal(JournalRelayValidationStatus.Failed, _state.ValidationStatus);
        Assert.Equal(["sales.order: No SELECT on journals.sales_order."], _state.ValidationMessages);
        _time.Advance(ValidationRetryInterval);
        await _log.WaitForAsync("claim:sales.order", cancellationToken);
        await service.StopAsync(cancellationToken);

        Assert.Equal(JournalRelayValidationStatus.Passed, _state.ValidationStatus);
        Assert.Equal(["sales.order: No index sales_order_relay_idx."], _state.ValidationMessages);
    }

    /// <summary>
    /// Startup checks that can't run, such as with the database down, leave the state failed, naming the
    /// exception's type only.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenChecksThatThrowWhenStartingThenTheStateIsFailedNamingTheExceptionType()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var strategy = new FakeRelayStrategy(_log).ThenThrowOnValidate(new TimeoutException("db-01 timed out"));
        using var service = CreateService(strategy, new RecordingPublisher(_log));
        await service.StartAsync(cancellationToken);

        await WaitForTimerAsync(ValidationRetryInterval, cancellationToken);
        await service.StopAsync(cancellationToken);

        Assert.Equal(JournalRelayValidationStatus.Failed, _state.ValidationStatus);
        var message = Assert.Single(_state.ValidationMessages);
        Assert.Contains(typeof(TimeoutException).FullName!, message, StringComparison.Ordinal);
        Assert.DoesNotContain("db-01", message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A batch whose publish keeps failing stays in the state as unacknowledged, since when its oldest event was
    /// recorded; an acknowledged batch, and a released partition, don't.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenBatchNotYetPublishedWhenRelayingThenTheStateHoldsItUntilAcknowledged()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var invoices = new PushedRelayClaim("invoices", _log);
        await using var orders = new PushedRelayClaim("orders", _log);
        var strategy = new FakeRelayStrategy(_log)
        {
            Partitions = [new RelayPartition("sales.invoice"), FakeRelayStrategy.Partition],
        };
        strategy.ThenClaim(invoices).ThenClaim(orders);
        using var service = CreateService(strategy, new PoisonedPublisher(_log, "sales.invoice"));

        await service.StartAsync(cancellationToken);
        invoices.Push(TestEvents.Create(1, "sales.invoice"));
        orders.Push(TestEvents.Create(2));
        await _log.WaitForAsync("publish:sales.invoice:1:failed", cancellationToken);
        await _log.WaitForAsync("ack:orders:2", cancellationToken);
        var unacknowledged = _state.Behind;
        await service.StopAsync(cancellationToken);

        Assert.Equal(["sales.invoice"], unacknowledged.Keys);
        Assert.Equal(TestEvents.Create(1).RecordedAt, unacknowledged["sales.invoice"]);
        Assert.Empty(_state.Behind);
    }

    /// <summary>
    /// #72: after a batch with more to read is acknowledged, the health check still reports the lag while the relay
    /// waits for the next batch, and only a batch that catches up clears it.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenBatchWithMoreToReadWhenAcknowledgedThenTheHealthCheckReportsTheLagUntilCaughtUp()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var claim = new PushedRelayClaim("one", _log);
        using var service = CreateService(new FakeRelayStrategy(_log).ThenClaim(claim), new RecordingPublisher(_log));
        var check = new JournalRelayHealthCheck(
            "orders-to-streams",
            _state,
            new JournalRelayOptions { LagThreshold = TimeSpan.FromMilliseconds(1) },
            _time);
        _time.Advance(TimeSpan.FromMinutes(1));

        await service.StartAsync(cancellationToken);
        await claim.WaitForReadAsync(cancellationToken);
        claim.Push(hasMore: true, TestEvents.Create(1));
        await claim.WaitForReadAsync(cancellationToken);
        var betweenBatches = await check.CheckHealthAsync(new HealthCheckContext(), cancellationToken);
        claim.Push(hasMore: false, TestEvents.Create(2));
        await claim.WaitForReadAsync(cancellationToken);
        var caughtUp = await check.CheckHealthAsync(new HealthCheckContext(), cancellationToken);
        await service.StopAsync(cancellationToken);

        Assert.Equal(HealthStatus.Degraded, betweenBatches.Status);
        Assert.Contains("sales.order", betweenBatches.Description, StringComparison.Ordinal);
        Assert.Equal(HealthStatus.Healthy, caughtUp.Status);
    }

    /// <summary>
    /// A strategy that guarantees less than the ordering the relay requires stops the relay when it starts, before it
    /// checks or claims anything.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenWeakerOrderingThanRequiredWhenStartingThenTheStartFails()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var strategy = new FakeRelayStrategy(_log) { Ordering = RelayOrdering.PerPartition };
        using var service = CreateService(strategy, new RecordingPublisher(_log), RelayOrdering.CommitOrder);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => service.StartAsync(cancellationToken));

        Assert.Contains("CommitOrder", exception.Message, StringComparison.Ordinal);
        Assert.Contains("PerPartition", exception.Message, StringComparison.Ordinal);
        Assert.Empty(_log.Entries);
    }

    /// <summary>
    /// A strategy that guarantees at least the ordering the relay requires starts.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenOrderingAtLeastTheRequiredWhenStartingThenRelays()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var strategy = new FakeRelayStrategy(_log) { Ordering = RelayOrdering.CommitOrder };
        using var service = CreateService(strategy, new RecordingPublisher(_log), RelayOrdering.PerPartition);

        await service.StartAsync(cancellationToken);
        await _log.WaitForAsync("claim:sales.order:held", cancellationToken);
        await service.StopAsync(cancellationToken);

        Assert.Equal(["validate", "partitions", "claim:sales.order:held"], _log.Entries);
    }

    /// <summary>
    /// An event the publisher can never take stalls only its own partition: it's retried, and never acknowledged, so
    /// it's never skipped, while another partition's events are published and acknowledged meanwhile.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenPoisonedEventWhenRelayingThenOnlyItsPartitionStalls()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var invoices = new PushedRelayClaim("invoices", _log);
        await using var orders = new PushedRelayClaim("orders", _log);
        var strategy = new FakeRelayStrategy(_log)
        {
            Partitions = [new RelayPartition("sales.invoice"), FakeRelayStrategy.Partition],
        };
        strategy.ThenClaim(invoices).ThenClaim(orders);
        using var service = CreateService(strategy, new PoisonedPublisher(_log, "sales.invoice"));

        await service.StartAsync(cancellationToken);
        invoices.Push(TestEvents.Create(1, "sales.invoice"));
        await _log.WaitForAsync("publish:sales.invoice:1:failed", cancellationToken);
        orders.Push(TestEvents.Create(2), TestEvents.Create(3));
        await _log.WaitForAsync("ack:orders:3", cancellationToken);
        foreach (var delay in new[] { RetryDelay, RetryDelay * 2 })
        {
            await WaitForTimerAsync(delay, cancellationToken);
            _time.Advance(delay);
        }

        await _log.WaitForAsync("publish:sales.invoice:1:failed", 3, cancellationToken);
        orders.Push(TestEvents.Create(4));
        await _log.WaitForAsync("ack:orders:4", cancellationToken);
        await service.StopAsync(cancellationToken);

        Assert.DoesNotContain(_log.Entries, entry => entry.StartsWith("ack:invoices", StringComparison.Ordinal));
        Assert.Equal(
            ["publish:sales.order:2,3", "ack:orders:3", "publish:sales.order:4", "ack:orders:4"],
            _log.Entries.Where(entry => entry.StartsWith("publish:sales.order", StringComparison.Ordinal) || entry.StartsWith("ack:orders", StringComparison.Ordinal)));
        Assert.Contains("dispose:invoices", _log.Entries);
    }

    /// <summary>
    /// Stopping the relay ends each partition and releases its claim.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenClaimedPartitionWhenStoppingThenReleasesTheClaim()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var claim = new PolledRelayClaim("one", _log, _time, PollDelay, []);
        using var service = CreateService(new FakeRelayStrategy(_log).ThenClaim(claim), new RecordingPublisher(_log));
        await service.StartAsync(cancellationToken);
        await WaitForTimerAsync(PollDelay, cancellationToken);

        await service.StopAsync(cancellationToken);

        Assert.Equal(["validate", "partitions", "claim:sales.order", "dispose:one"], _log.Entries);
    }

    /// <summary>
    /// Once the relay has stopped, its state says so, for its health check.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenRunningRelayWhenStoppingThenTheStateIsStopped()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var claim = new PolledRelayClaim("one", _log, _time, PollDelay, []);
        using var service = CreateService(new FakeRelayStrategy(_log).ThenClaim(claim), new RecordingPublisher(_log));
        await service.StartAsync(cancellationToken);
        await WaitForTimerAsync(PollDelay, cancellationToken);
        var stoppedWhileRunning = _state.IsStopped;

        await service.StopAsync(cancellationToken);

        Assert.False(stoppedWhileRunning);
        Assert.True(_state.IsStopped);
    }

    private JournalRelayService CreateService(
        IJournalRelayStrategy strategy,
        IJournalEventPublisher publisher,
        RelayOrdering? requiredOrdering = null) =>
        new(
            "orders-to-streams",
            strategy,
            publisher,
            new JournalRelayOptions
            {
                RequiredOrdering = requiredOrdering,
                ClaimInterval = ClaimInterval,
                PublishRetryInitialDelay = RetryDelay,
                PublishRetryMaxDelay = MaxRetryDelay,
                ValidationRetryInterval = ValidationRetryInterval,
            },
            _state,
            _telemetry.Telemetry,
            _time,
            NullLogger<JournalRelayService>.Instance);

    // Waits until the relay arms a timer of a length, skipping the others it armed meanwhile.
    private async Task WaitForTimerAsync(TimeSpan dueTime, CancellationToken cancellationToken)
    {
        while (await _time.NextTimerAsync(cancellationToken) != dueTime)
        {
        }
    }
}
