// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Benchmarks.Infrastructure;

using Escendit.Orleans.EventSourcing.Cairn.Relay;

/// <summary>
/// A publisher that takes every batch at once and counts its events, so a benchmark measures the relay, not a broker.
/// </summary>
/// <param name="expected">The number of events after which <see cref="Completed"/> completes.</param>
public sealed class CountingPublisher(int expected) : IJournalEventPublisher
{
    private readonly TaskCompletionSource _completed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _published;

    /// <summary>
    /// Gets a task that completes once the expected number of events is published.
    /// </summary>
    /// <value>The task.</value>
    public Task Completed => _completed.Task;

    /// <inheritdoc />
    public Task PublishAsync(string aggregateType, IReadOnlyList<RelayedEvent> events, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(events);
        if (Interlocked.Add(ref _published, events.Count) >= expected)
        {
            _completed.TrySetResult();
        }

        return Task.CompletedTask;
    }
}
