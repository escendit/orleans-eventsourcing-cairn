// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Relay.Tests.Fakes;

/// <summary>
/// A publisher that logs each batch, and always fails the batches of one aggregate type, as a broker does with an
/// event it can never take.
/// </summary>
/// <param name="log">The log.</param>
/// <param name="poisoned">The aggregate type whose batches always fail.</param>
public sealed class PoisonedPublisher(RelayLog log, string poisoned) : IJournalEventPublisher
{
    /// <inheritdoc />
    public Task PublishAsync(string aggregateType, IReadOnlyList<RelayedEvent> events, CancellationToken cancellationToken)
    {
        var entry = $"publish:{aggregateType}:{TestEvents.Describe(events)}";
        if (string.Equals(aggregateType, poisoned, StringComparison.Ordinal))
        {
            log.Add($"{entry}:failed");
            throw new InvalidOperationException("The broker can never take this event.");
        }

        log.Add(entry);
        return Task.CompletedTask;
    }
}
