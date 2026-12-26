// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Relay.Hosting;

using System.Collections.Concurrent;
using Escendit.Orleans.EventSourcing.Cairn.Relay.Strategies;

/// <summary>
/// What one relay instance knows about itself, for its health check: the outcome of its startup checks, and, for each
/// partition it holds that's behind, since when (ADR 0010).
/// </summary>
/// <remarks>
/// <para>
/// A partition is behind from the <c>recorded_at</c> of the oldest event it read and hasn't acknowledged yet. Once a
/// batch is acknowledged with <see cref="RelayBatch.HasMore"/>, it's behind from the <c>recorded_at</c> of the batch's
/// newest event, until the next batch is read. Once a batch without it is acknowledged, or the partition is released,
/// it isn't behind.
/// </para>
/// <para>The relay loop writes it, and the health check reads it; neither queries the journal for it.</para>
/// </remarks>
internal sealed class JournalRelayState
{
    private readonly ConcurrentDictionary<string, Lag> _behind = new(StringComparer.Ordinal);
    private volatile Outcome _validation = new(JournalRelayValidationStatus.Pending, []);
    private volatile bool _stopped;

    /// <summary>
    /// Gets where the startup checks are.
    /// </summary>
    /// <value>The status.</value>
    public JournalRelayValidationStatus ValidationStatus => _validation.Status;

    /// <summary>
    /// Gets a value indicating whether the relay has stopped, and so publishes nothing.
    /// </summary>
    /// <value><see langword="true"/> once the relay has stopped.</value>
    public bool IsStopped => _stopped;

    /// <summary>
    /// Gets what the last run of the startup checks found: errors and warnings, or why they couldn't run.
    /// </summary>
    /// <value>The messages, each naming the aggregate type it's about.</value>
    public IReadOnlyList<string> ValidationMessages => _validation.Messages;

    /// <summary>
    /// Gets, for each partition held that's behind, the <c>recorded_at</c> its lag is measured from.
    /// </summary>
    /// <value>A snapshot, by partition name.</value>
    public IReadOnlyDictionary<string, DateTimeOffset> Behind =>
        _behind.ToDictionary(entry => entry.Key, entry => entry.Value.Since, StringComparer.Ordinal);

    /// <summary>
    /// Records the outcome of a run of the startup checks.
    /// </summary>
    /// <param name="status">Passed or failed.</param>
    /// <param name="messages">What they found.</param>
    public void Validated(JournalRelayValidationStatus status, IReadOnlyList<string> messages) =>
        _validation = new Outcome(status, [.. messages]);

    /// <summary>
    /// Records that the relay has stopped: it holds no partition, and publishes nothing.
    /// </summary>
    public void Stopped() => _stopped = true;

    /// <summary>
    /// Records that a partition's batch is read, and not yet acknowledged.
    /// </summary>
    /// <param name="partition">The partition's name.</param>
    /// <param name="events">The batch's events. Never empty.</param>
    public void Read(string partition, IReadOnlyList<RelayedEvent> events)
    {
        var oldest = new Lag(events.Min(relayedEvent => relayedEvent.RecordedAt), Acknowledged: false);

        // An earlier read not yet acknowledged keeps its older event; a batch acknowledged before gives way.
        _behind.AddOrUpdate(
            partition,
            oldest,
            (_, earlier) => !earlier.Acknowledged && earlier.Since < oldest.Since ? earlier : oldest);
    }

    /// <summary>
    /// Records that a partition's batch is acknowledged: nothing it read is left unpublished. With
    /// <see cref="RelayBatch.HasMore"/>, the partition stays behind, from the batch's newest event; without it, the
    /// partition has caught up.
    /// </summary>
    /// <param name="partition">The partition's name.</param>
    /// <param name="batch">The acknowledged batch.</param>
    public void Acknowledged(string partition, RelayBatch batch)
    {
        if (batch.HasMore)
        {
            _behind[partition] = new Lag(batch.Events.Max(relayedEvent => relayedEvent.RecordedAt), Acknowledged: true);
        }
        else
        {
            _behind.TryRemove(partition, out _);
        }
    }

    /// <summary>
    /// Records that the instance no longer holds a partition.
    /// </summary>
    /// <param name="partition">The partition's name.</param>
    public void Released(string partition) => _behind.TryRemove(partition, out _);

    // Since when a partition is behind, and whether that's from a batch already acknowledged.
    private readonly record struct Lag(DateTimeOffset Since, bool Acknowledged);

    private sealed record Outcome(JournalRelayValidationStatus Status, IReadOnlyList<string> Messages);
}
