// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Relay.Tests.Fakes;

using System.Runtime.CompilerServices;
using System.Threading.Channels;
using Escendit.Orleans.EventSourcing.Cairn.Relay.Strategies;

/// <summary>
/// A claim the database pushes batches to, as logical replication does: a test pushes them, and can lose the claim.
/// </summary>
/// <param name="name">The claim's name in the log.</param>
/// <param name="log">The log.</param>
public sealed class PushedRelayClaim(string name, RelayLog log) : IRelayClaim
{
    private readonly CancellationTokenSource _lost = new();
    private readonly Channel<RelayBatch> _batches = Channel.CreateUnbounded<RelayBatch>();
    private readonly SemaphoreSlim _reading = new(0);
    private int _disposed;

    /// <inheritdoc />
    public CancellationToken Lost => _lost.Token;

    /// <summary>
    /// Pushes a batch of events.
    /// </summary>
    /// <param name="events">The events.</param>
    public void Push(params RelayedEvent[] events) => Push(hasMore: false, events);

    /// <summary>
    /// Pushes a batch of events, saying whether more follow it.
    /// </summary>
    /// <param name="hasMore">Whether more events follow the batch.</param>
    /// <param name="events">The events.</param>
    public void Push(bool hasMore, params RelayedEvent[] events)
    {
        ArgumentNullException.ThrowIfNull(events);
        _batches.Writer.TryWrite(
            new RelayBatch(events, new NumberedPosition(events[^1].AggregateVersion)) { HasMore = hasMore });
    }

    /// <summary>
    /// Waits until the relay asks for its next batch: the first, or the one after it acknowledged the last.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that completes when the relay asks.</returns>
    public Task WaitForReadAsync(CancellationToken cancellationToken) => _reading.WaitAsync(cancellationToken);

    /// <summary>
    /// Loses the claim, as when its connection is lost.
    /// </summary>
    public void Lose() => _lost.Cancel();

    /// <inheritdoc />
    public async IAsyncEnumerable<RelayBatch> ReadAsync([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        while (true)
        {
            _reading.Release();
            yield return await _batches.Reader.ReadAsync(cancellationToken);
        }
    }

    /// <inheritdoc />
    public Task AcknowledgeAsync(RelayBatch batch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(batch);
        log.Add($"ack:{name}:{((NumberedPosition)batch.Position).Number}");
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    /// <remarks>Logs the first dispose only: the relay disposes the claim, and the test disposes it again.</remarks>
    public ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            log.Add($"dispose:{name}");
            _lost.Dispose();
            _reading.Dispose();
        }

        return ValueTask.CompletedTask;
    }
}
