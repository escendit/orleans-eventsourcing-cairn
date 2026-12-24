// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Relay.Tests.Fakes;

/// <summary>
/// A publisher that logs each batch, and fails a number of times first.
/// </summary>
/// <param name="log">The log.</param>
/// <param name="failures">How many publishes fail before the first succeeds.</param>
public sealed class RecordingPublisher(RelayLog log, int failures = 0) : IJournalEventPublisher
{
    private int _failures = failures;

    /// <inheritdoc />
    public Task PublishAsync(string aggregateType, IReadOnlyList<RelayedEvent> events, CancellationToken cancellationToken)
    {
        var entry = $"publish:{aggregateType}:{TestEvents.Describe(events)}";
        if (Interlocked.Decrement(ref _failures) >= 0)
        {
            log.Add($"{entry}:failed");
            throw new InvalidOperationException("The broker is unavailable.");
        }

        log.Add(entry);
        return Task.CompletedTask;
    }
}
