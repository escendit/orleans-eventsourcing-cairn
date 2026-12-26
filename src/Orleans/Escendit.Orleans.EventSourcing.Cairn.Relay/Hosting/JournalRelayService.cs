// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Relay.Hosting;

using Escendit.Orleans.EventSourcing.Cairn.Relay.Diagnostics;
using Escendit.Orleans.EventSourcing.Cairn.Relay.Strategies;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

/// <summary>
/// The relay loop of one relay: it claims the partitions it can, publishes each batch a claim reads, and
/// acknowledges a batch only after it's published (see ADR 0007).
/// </summary>
/// <remarks>
/// A publish that fails is retried, the same batch, with capped exponential backoff, and never acknowledged until it
/// succeeds. A lost claim, or a read or acknowledgement that fails, ends the partition's task and releases its claim;
/// the next claim cycle claims it again, and reads from the last acknowledged position, so a batch may be published
/// twice, never skipped.
/// </remarks>
internal sealed partial class JournalRelayService : BackgroundService
{
    private readonly string _name;
    private readonly IJournalRelayStrategy _strategy;
    private readonly IJournalEventPublisher _publisher;
    private readonly JournalRelayOptions _options;
    private readonly JournalRelayState _state;
    private readonly JournalRelayTelemetry _telemetry;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<JournalRelayService> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="JournalRelayService"/> class.
    /// </summary>
    /// <param name="name">The relay's name.</param>
    /// <param name="strategy">The relay's strategy.</param>
    /// <param name="publisher">The relay's publisher.</param>
    /// <param name="options">The relay's options, validated.</param>
    /// <param name="state">The relay's state, which its health check reports.</param>
    /// <param name="telemetry">The relay's spans and metrics.</param>
    /// <param name="timeProvider">The clock every wait goes through.</param>
    /// <param name="logger">The logger.</param>
    public JournalRelayService(
        string name,
        IJournalRelayStrategy strategy,
        IJournalEventPublisher publisher,
        JournalRelayOptions options,
        JournalRelayState state,
        JournalRelayTelemetry telemetry,
        TimeProvider timeProvider,
        ILogger<JournalRelayService> logger)
    {
        _name = name;
        _strategy = strategy;
        _publisher = publisher;
        _options = options;
        _state = state;
        _telemetry = telemetry;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    /// <inheritdoc />
    /// <exception cref="InvalidOperationException">
    /// The strategy guarantees less than <see cref="JournalRelayOptions.RequiredOrdering"/>.
    /// </exception>
    public override Task StartAsync(CancellationToken cancellationToken)
    {
        if (_options.RequiredOrdering is { } required && _strategy.Ordering < required)
        {
            throw new InvalidOperationException(
                $"The relay '{_name}' requires the ordering {required}, but its strategy guarantees only "
                + $"{_strategy.Ordering}. It relays nothing.");
        }

        return base.StartAsync(cancellationToken);
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        Dictionary<RelayPartition, Task> running = [];
        try
        {
            await ValidateAsync(stoppingToken);
            while (true)
            {
                foreach (var done in running.Where(partition => partition.Value.IsCompleted).ToList())
                {
                    running.Remove(done.Key);
                }

                await ClaimAsync(running, stoppingToken);
                await Task.Delay(_options.ClaimInterval, _timeProvider, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Stopping.
        }
        finally
        {
            // Each partition's task ends on the same token, and releases its claim.
            await Task.WhenAll(running.Values);
            _state.Stopped();
        }
    }

    private static IEnumerable<(string AggregateType, IReadOnlyList<RelayedEvent> Events)> ByAggregateType(
        IReadOnlyList<RelayedEvent> events)
    {
        var start = 0;
        for (var i = 1; i <= events.Count; i++)
        {
            if (i == events.Count
                || !string.Equals(events[i].AggregateType, events[start].AggregateType, StringComparison.Ordinal))
            {
                yield return (events[start].AggregateType, events.Skip(start).Take(i - start).ToList());
                start = i;
            }
        }
    }

    // Runs the strategy's startup checks until they find no error, and publishes nothing before.
    private async Task ValidateAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            var errors = 0;
            List<string> messages = [];
            try
            {
                foreach (var finding in await _strategy.ValidateAsync(_name, cancellationToken))
                {
                    if (finding.Severity == RelayFindingSeverity.Error)
                    {
                        errors++;
                        LogValidationError(_name, finding.AggregateType, finding.Message);
                    }
                    else
                    {
                        LogValidationWarning(_name, finding.AggregateType, finding.Message);
                    }

                    messages.Add($"{finding.AggregateType ?? "the journal"}: {finding.Message}");
                }
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
            {
                errors++;
                LogValidationFailed(exception, _name);

                // The exception's type only: its message may name a host or hold data.
                messages =
                [
                    $"the journal: the startup checks couldn't run ({exception.GetType().FullName}); they run again "
                    + $"in {_options.ValidationRetryInterval}.",
                ];
            }

            _state.Validated(
                errors == 0 ? JournalRelayValidationStatus.Passed : JournalRelayValidationStatus.Failed,
                messages);
            if (errors == 0)
            {
                return;
            }

            await Task.Delay(_options.ValidationRetryInterval, _timeProvider, cancellationToken);
        }
    }

    private async Task ClaimAsync(Dictionary<RelayPartition, Task> running, CancellationToken cancellationToken)
    {
        IReadOnlyList<RelayPartition> partitions;
        try
        {
            partitions = await _strategy.GetPartitionsAsync(_name, cancellationToken);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            LogPartitionsFailed(exception, _name);
            return;
        }

        foreach (var partition in partitions.Where(partition => !running.ContainsKey(partition)))
        {
            IRelayClaim? claim;
            try
            {
                claim = await _strategy.TryClaimAsync(_name, partition, cancellationToken);
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
            {
                LogClaimFailed(exception, _name, partition.Name);
                continue;
            }

            if (claim is not null)
            {
                LogClaimed(_name, partition.Name);
                running[partition] = RelayAsync(partition, claim, cancellationToken);
            }
        }
    }

    private async Task RelayAsync(RelayPartition partition, IRelayClaim claim, CancellationToken stoppingToken)
    {
        // Let the claim cycle go on while this partition starts.
        await Task.Yield();
        await using (claim)
        {
            using var relaying = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken, claim.Lost);
            try
            {
                await foreach (var batch in claim.ReadAsync(relaying.Token).WithCancellation(relaying.Token))
                {
                    _state.Read(partition.Name, batch.Events);
                    foreach (var (aggregateType, events) in ByAggregateType(batch.Events))
                    {
                        await PublishAsync(partition, aggregateType, events, relaying.Token);
                    }

                    await claim.AcknowledgeAsync(batch, relaying.Token);
                    _state.Acknowledged(partition.Name, batch);
                }
            }
            catch (OperationCanceledException) when (relaying.IsCancellationRequested)
            {
                if (claim.Lost.IsCancellationRequested)
                {
                    LogClaimLost(_name, partition.Name);
                }
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                LogPartitionFailed(exception, _name, partition.Name);
            }
            finally
            {
                _state.Released(partition.Name);
            }
        }
    }

    // Publishes until the publisher succeeds, waiting longer after each failure, up to the cap.
    private async Task PublishAsync(
        RelayPartition partition,
        string aggregateType,
        IReadOnlyList<RelayedEvent> events,
        CancellationToken cancellationToken)
    {
        var delay = _options.PublishRetryInitialDelay;
        var attempt = 0;
        while (true)
        {
            attempt++;
            if (attempt > 1)
            {
                _telemetry.Retried(_name, aggregateType);
            }

            var operation = _telemetry.StartPublish(_name, aggregateType, events.Count);
            try
            {
                await _publisher.PublishAsync(aggregateType, events, cancellationToken);
                _telemetry.CompletePublish(operation, events);
                return;
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
            {
                _telemetry.FailPublish(operation, exception);
                LogPublishFailed(exception, _name, partition.Name, attempt, delay);
            }
            catch (Exception exception)
            {
                // Stopping, or the claim is lost: the attempt ends, and isn't a broker's failure to count.
                operation.Activity?.SetTag(JournalRelayTelemetryTags.ErrorType, exception.GetType().FullName);
                operation.Activity?.Dispose();
                throw;
            }

            await Task.Delay(delay, _timeProvider, cancellationToken);
            delay = delay * 2 > _options.PublishRetryMaxDelay ? _options.PublishRetryMaxDelay : delay * 2;
        }
    }

    [LoggerMessage(
        EventId = 1,
        Level = LogLevel.Error,
        Message = "The relay {Relay} publishes nothing: its startup checks found an error for {AggregateType}: {Finding}")]
    private partial void LogValidationError(string relay, string? aggregateType, string finding);

    [LoggerMessage(
        EventId = 2,
        Level = LogLevel.Warning,
        Message = "The relay {Relay}'s startup checks found a warning for {AggregateType}: {Finding}")]
    private partial void LogValidationWarning(string relay, string? aggregateType, string finding);

    [LoggerMessage(
        EventId = 3,
        Level = LogLevel.Error,
        Message = "The relay {Relay} publishes nothing: its startup checks failed")]
    private partial void LogValidationFailed(Exception exception, string relay);

    [LoggerMessage(
        EventId = 4,
        Level = LogLevel.Error,
        Message = "The relay {Relay} couldn't list its partitions; it tries again")]
    private partial void LogPartitionsFailed(Exception exception, string relay);

    [LoggerMessage(
        EventId = 5,
        Level = LogLevel.Error,
        Message = "The relay {Relay} couldn't claim the partition {Partition}; it tries again")]
    private partial void LogClaimFailed(Exception exception, string relay, string partition);

    [LoggerMessage(
        EventId = 6,
        Level = LogLevel.Information,
        Message = "The relay {Relay} claimed the partition {Partition}")]
    private partial void LogClaimed(string relay, string partition);

    [LoggerMessage(
        EventId = 7,
        Level = LogLevel.Warning,
        Message = "The relay {Relay} lost its claim on the partition {Partition}; it claims it again")]
    private partial void LogClaimLost(string relay, string partition);

    [LoggerMessage(
        EventId = 8,
        Level = LogLevel.Error,
        Message = "The relay {Relay} stopped relaying the partition {Partition}; it claims it again")]
    private partial void LogPartitionFailed(Exception exception, string relay, string partition);

    [LoggerMessage(
        EventId = 9,
        Level = LogLevel.Warning,
        Message = "The relay {Relay} couldn't publish a batch of the partition {Partition} (attempt {Attempt}); it tries again in {Delay}")]
    private partial void LogPublishFailed(
        Exception exception,
        string relay,
        string partition,
        int attempt,
        TimeSpan delay);
}
