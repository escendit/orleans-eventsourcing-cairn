// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Relay.Hosting;

using System.Collections.Concurrent;

/// <summary>
/// What one relay instance knows about itself, for its health check: the outcome of its startup checks, and, for each
/// partition it holds, when the oldest event it read and hasn't acknowledged yet was recorded.
/// </summary>
/// <remarks>
/// The relay loop writes it, and the health check reads it; neither queries the journal for it.
/// </remarks>
internal sealed class JournalRelayState
{
    private readonly ConcurrentDictionary<string, DateTimeOffset> _unacknowledged = new(StringComparer.Ordinal);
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
    /// Gets, for each partition held, when the oldest event read and not yet acknowledged was recorded.
    /// </summary>
    /// <value>A snapshot, by partition name.</value>
    public IReadOnlyDictionary<string, DateTimeOffset> Unacknowledged => _unacknowledged.ToDictionary(StringComparer.Ordinal);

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
        var oldest = events.Min(relayedEvent => relayedEvent.RecordedAt);
        _unacknowledged.AddOrUpdate(partition, oldest, (_, earlier) => earlier < oldest ? earlier : oldest);
    }

    /// <summary>
    /// Records that a partition's batch is acknowledged: nothing it read is left unpublished.
    /// </summary>
    /// <param name="partition">The partition's name.</param>
    public void Acknowledged(string partition) => _unacknowledged.TryRemove(partition, out _);

    /// <summary>
    /// Records that the instance no longer holds a partition.
    /// </summary>
    /// <param name="partition">The partition's name.</param>
    public void Released(string partition) => _unacknowledged.TryRemove(partition, out _);

    private sealed record Outcome(JournalRelayValidationStatus Status, IReadOnlyList<string> Messages);
}
