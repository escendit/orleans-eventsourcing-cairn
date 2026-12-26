// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Relay.Tests.Fakes;

using System.Runtime.CompilerServices;
using Escendit.Orleans.EventSourcing.Cairn.Relay.Strategies;

/// <summary>
/// A claim that polls, as a database without notifications does: it reads up to two events at a time, and waits on
/// the clock while there's nothing new.
/// </summary>
/// <param name="name">The claim's name in the log.</param>
/// <param name="log">The log.</param>
/// <param name="timeProvider">The clock it polls on.</param>
/// <param name="pollDelay">How long it waits while there's nothing new.</param>
/// <param name="events">The events it reads.</param>
public sealed class PolledRelayClaim(
    string name,
    RelayLog log,
    TimeProvider timeProvider,
    TimeSpan pollDelay,
    IReadOnlyList<RelayedEvent> events) : IRelayClaim
{
    private readonly CancellationTokenSource _lost = new();
    private int _disposed;
    private int _read;

    /// <inheritdoc />
    public CancellationToken Lost => _lost.Token;

    /// <inheritdoc />
    public async IAsyncEnumerable<RelayBatch> ReadAsync([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        while (true)
        {
            var batch = events.Skip(_read).Take(2).ToList();
            if (batch.Count == 0)
            {
                await Task.Delay(pollDelay, timeProvider, cancellationToken);
                continue;
            }

            _read += batch.Count;
            yield return new RelayBatch(batch, new NumberedPosition(batch[^1].AggregateVersion))
            {
                HasMore = _read < events.Count,
            };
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
        }

        return ValueTask.CompletedTask;
    }
}
