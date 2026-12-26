// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Relay;

using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Relay.Contract;
using Escendit.Orleans.EventSourcing.Cairn.Relay;
using Escendit.Orleans.EventSourcing.Cairn.Relay.Strategies;

/// <summary>
/// What a relay did, as its publisher and its acknowledgements saw it: a publisher that fails a number of times first,
/// and a strategy that passes through to the real one and records each acknowledgement.
/// </summary>
/// <param name="journal">The journal, which numbers the events.</param>
/// <param name="failures">How many publishes fail before the first succeeds.</param>
public sealed class ObservedRelay(IRelayContractJournal journal, int failures = 0) : IJournalEventPublisher
{
    private readonly ConcurrentQueue<(string AggregateType, int[] Numbers)> _published = new();
    private readonly ConcurrentDictionary<int, TaskCompletionSource> _acknowledged = new();
    private readonly ConcurrentDictionary<int, TaskCompletionSource> _readPast = new();
    private readonly ConcurrentQueue<TaskCompletionSource<int>> _validationWaiters = new();
    private int _failures = failures;
    private int _failed;
    private int _validations;

    /// <summary>
    /// Gets each successful publish, in order: the aggregate type and the events' numbers.
    /// </summary>
    /// <value>The publishes.</value>
    public IReadOnlyList<(string AggregateType, int[] Numbers)> Published => [.. _published];

    /// <summary>
    /// Gets how many publishes failed.
    /// </summary>
    /// <value>The number.</value>
    public int Failed => Volatile.Read(ref _failed);

    /// <summary>
    /// Waits until the strategy's startup checks have run a number of times, each to its end.
    /// </summary>
    /// <param name="count">The number of runs.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that completes once they have.</returns>
    public async Task WaitForValidationsAsync(int count, CancellationToken cancellationToken)
    {
        while (Volatile.Read(ref _validations) < count)
        {
            var waiter = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
            _validationWaiters.Enqueue(waiter);
            if (Volatile.Read(ref _validations) >= count)
            {
                return;
            }

            await waiter.Task.WaitAsync(cancellationToken);
        }
    }

    /// <summary>
    /// Wraps a strategy, so its acknowledgements are recorded.
    /// </summary>
    /// <param name="strategy">The real strategy.</param>
    /// <returns>The wrapping strategy.</returns>
    public IJournalRelayStrategy Observe(IJournalRelayStrategy strategy)
    {
        ArgumentNullException.ThrowIfNull(strategy);
        return new Strategy(strategy, this);
    }

    /// <summary>
    /// Waits until the batch that ends with an event is acknowledged.
    /// </summary>
    /// <param name="number">The number of the last event in the batch.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that completes once it's acknowledged.</returns>
    public Task WaitForAcknowledgedAsync(int number, CancellationToken cancellationToken) =>
        Acknowledgement(number).Task.WaitAsync(cancellationToken);

    /// <summary>
    /// Waits until the relay asks for the batch after the one that ends with an event, which it does only once it has
    /// acknowledged that batch and recorded it in its state.
    /// </summary>
    /// <param name="number">The number of the last event in the batch.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that completes once it asks.</returns>
    public Task WaitForReadPastAsync(int number, CancellationToken cancellationToken) =>
        ReadPast(number).Task.WaitAsync(cancellationToken);

    /// <inheritdoc />
    public Task PublishAsync(string aggregateType, IReadOnlyList<RelayedEvent> events, CancellationToken cancellationToken)
    {
        if (Interlocked.Decrement(ref _failures) >= 0)
        {
            Interlocked.Increment(ref _failed);
            throw new InvalidOperationException("The broker is unavailable.");
        }

        _published.Enqueue((aggregateType, [.. events.Select(journal.NumberOf)]));
        return Task.CompletedTask;
    }

    private int NumberOf(RelayedEvent relayedEvent) => journal.NumberOf(relayedEvent);

    private void Validated()
    {
        var validations = Interlocked.Increment(ref _validations);
        while (_validationWaiters.TryDequeue(out var waiter))
        {
            waiter.TrySetResult(validations);
        }
    }

    private TaskCompletionSource Acknowledgement(int number) =>
        _acknowledged.GetOrAdd(number, _ => new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));

    private TaskCompletionSource ReadPast(int number) =>
        _readPast.GetOrAdd(number, _ => new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));

    private sealed class Strategy(IJournalRelayStrategy inner, ObservedRelay owner) : IJournalRelayStrategy
    {
        public RelayOrdering Ordering => inner.Ordering;

        public Task<IReadOnlyList<RelayPartition>> GetPartitionsAsync(string relay, CancellationToken cancellationToken) =>
            inner.GetPartitionsAsync(relay, cancellationToken);

        public async Task<IRelayClaim?> TryClaimAsync(string relay, RelayPartition partition, CancellationToken cancellationToken) =>
            await inner.TryClaimAsync(relay, partition, cancellationToken) is { } claim ? new Claim(claim, owner) : null;

        public async Task<IReadOnlyList<RelayValidationFinding>> ValidateAsync(string relay, CancellationToken cancellationToken)
        {
            var findings = await inner.ValidateAsync(relay, cancellationToken);
            owner.Validated();
            return findings;
        }
    }

    private sealed class Claim(IRelayClaim inner, ObservedRelay owner) : IRelayClaim
    {
        public CancellationToken Lost => inner.Lost;

        public async IAsyncEnumerable<RelayBatch> ReadAsync([EnumeratorCancellation] CancellationToken cancellationToken)
        {
            await foreach (var batch in inner.ReadAsync(cancellationToken))
            {
                yield return batch;

                // The relay asks for the next batch: it's done with this one.
                owner.ReadPast(owner.NumberOf(batch.Events[^1])).TrySetResult();
            }
        }

        public async Task AcknowledgeAsync(RelayBatch batch, CancellationToken cancellationToken)
        {
            await inner.AcknowledgeAsync(batch, cancellationToken);
            owner.Acknowledgement(owner.NumberOf(batch.Events[^1])).TrySetResult();
        }

        public ValueTask DisposeAsync() => inner.DisposeAsync();
    }
}
