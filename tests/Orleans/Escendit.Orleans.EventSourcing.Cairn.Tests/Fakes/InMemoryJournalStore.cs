// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Tests.Fakes;

using System.Runtime.CompilerServices;
using Escendit.Orleans.EventSourcing.Cairn.Journal;

/// <summary>
/// A journal store and snapshot store in memory, with the same rules as the real one: an append succeeds only at the
/// stream's current version, and a snapshot is written only at a stored event, and only forward or to another state.
/// It records every append and snapshot write it's asked for.
/// </summary>
internal sealed class InMemoryJournalStore : IJournalStore, IJournalSnapshotStore
{
    /// <summary>
    /// The time every appended event is recorded at.
    /// </summary>
    public static readonly DateTimeOffset RecordedAt = new(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);

    private readonly Dictionary<JournalStreamId, List<RecordedJournalEvent>> _streams = [];
    private readonly Dictionary<JournalStreamId, (JournalSnapshot Snapshot, Guid EventId)> _snapshots = [];

    /// <summary>
    /// Gets every append the store was asked for, with its outcome.
    /// </summary>
    /// <value>The appends.</value>
    public List<(JournalStreamId Stream, int ExpectedVersion, IReadOnlyList<JournalEvent> Events, bool Result)> Appends { get; } = [];

    /// <summary>
    /// Gets every snapshot write the store was asked for, with its outcome.
    /// </summary>
    /// <value>The writes.</value>
    public List<(JournalStreamId Stream, JournalSnapshot Snapshot, bool Result)> SnapshotWrites { get; } = [];

    /// <summary>
    /// Gets every read after a version the store was asked for.
    /// </summary>
    /// <value>The streams and versions.</value>
    public List<(JournalStreamId Stream, int Version)> ReadsAfter { get; } = [];

    /// <summary>
    /// Gets a stream's events.
    /// </summary>
    /// <param name="stream">The stream.</param>
    /// <returns>Its events, in version order.</returns>
    public IReadOnlyList<RecordedJournalEvent> this[JournalStreamId stream] =>
        _streams.TryGetValue(stream, out var events) ? events : [];

    /// <summary>
    /// Puts an event in a stream as it's given, gaps included, as a fixture would.
    /// </summary>
    /// <param name="stream">The stream.</param>
    /// <param name="recorded">The event.</param>
    public void Seed(JournalStreamId stream, RecordedJournalEvent recorded) => Events(stream).Add(recorded);

    /// <inheritdoc />
    public Task<bool> AppendAsync(
        JournalStreamId stream,
        int expectedVersion,
        IReadOnlyList<JournalEvent> events,
        CancellationToken cancellationToken)
    {
        JournalEventGuard.CheckAppend(stream, expectedVersion, events);
        var stored = Events(stream);
        var result = stored.Count == expectedVersion;
        if (result)
        {
            stored.AddRange(events.Select((@event, i) => new RecordedJournalEvent(expectedVersion + i + 1, @event, RecordedAt)));
        }

        Appends.Add((stream, expectedVersion, events, result));
        return Task.FromResult(result);
    }

    /// <inheritdoc />
    public async IAsyncEnumerable<RecordedJournalEvent> ReadAsync(
        JournalStreamId stream,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        foreach (var recorded in this[stream])
        {
            cancellationToken.ThrowIfCancellationRequested();
            await Task.Yield();
            yield return recorded;
        }
    }

    /// <summary>
    /// Gets a stream's stored snapshot.
    /// </summary>
    /// <param name="stream">The stream.</param>
    /// <returns>The snapshot, or <see langword="null"/>.</returns>
    public JournalSnapshot? SnapshotOf(JournalStreamId stream) =>
        _snapshots.TryGetValue(stream, out var stored) ? stored.Snapshot : null;

    /// <summary>
    /// Puts a snapshot in a stream as it's given, taken at an event with the given id, as a test needs it.
    /// </summary>
    /// <param name="stream">The stream.</param>
    /// <param name="snapshot">The snapshot.</param>
    /// <param name="eventId">The id of the event it was taken at.</param>
    public void SeedSnapshot(JournalStreamId stream, JournalSnapshot snapshot, Guid eventId) =>
        _snapshots[stream] = (snapshot, eventId);

    /// <inheritdoc />
    public Task<JournalSnapshotRead> ReadSnapshotAsync(
        JournalStreamId stream,
        int stateVersion,
        string stateHash,
        CancellationToken cancellationToken)
    {
        JournalEventGuard.CheckStream(stream);
        if (!_snapshots.TryGetValue(stream, out var stored))
        {
            return Task.FromResult(new JournalSnapshotRead(JournalSnapshotStatus.Missing, null));
        }

        if (stored.Snapshot.StateVersion != stateVersion
            || !string.Equals(stored.Snapshot.StateHash, stateHash, StringComparison.Ordinal))
        {
            return Task.FromResult(new JournalSnapshotRead(JournalSnapshotStatus.StateMismatch, null));
        }

        return Task.FromResult(EventIdAt(stream, stored.Snapshot.Version) == stored.EventId
            ? new JournalSnapshotRead(JournalSnapshotStatus.Usable, stored.Snapshot)
            : new JournalSnapshotRead(JournalSnapshotStatus.EventMismatch, null));
    }

    /// <inheritdoc />
    public IAsyncEnumerable<RecordedJournalEvent> ReadAfterAsync(
        JournalStreamId stream,
        int version,
        CancellationToken cancellationToken)
    {
        JournalEventGuard.CheckStream(stream);
        ArgumentOutOfRangeException.ThrowIfNegative(version);
        ReadsAfter.Add((stream, version));
        return ReadCoreAsync(this[stream].Where(recorded => recorded.Version > version).ToList(), cancellationToken);
    }

    /// <inheritdoc />
    public Task<bool> WriteSnapshotAsync(
        JournalStreamId stream,
        JournalSnapshot snapshot,
        CancellationToken cancellationToken)
    {
        JournalEventGuard.CheckSnapshot(stream, snapshot);
        var result = false;
        if (EventIdAt(stream, snapshot.Version) is { } eventId)
        {
            result = !_snapshots.TryGetValue(stream, out var stored)
                || stored.Snapshot.StateVersion != snapshot.StateVersion
                || !string.Equals(stored.Snapshot.StateHash, snapshot.StateHash, StringComparison.Ordinal)
                || snapshot.Version > stored.Snapshot.Version;
            if (result)
            {
                _snapshots[stream] = (snapshot with { Data = snapshot.Data.ToArray() }, eventId);
            }
        }

        SnapshotWrites.Add((stream, snapshot, result));
        return Task.FromResult(result);
    }

    private static async IAsyncEnumerable<RecordedJournalEvent> ReadCoreAsync(
        List<RecordedJournalEvent> events,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        foreach (var recorded in events)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await Task.Yield();
            yield return recorded;
        }
    }

    private Guid? EventIdAt(JournalStreamId stream, int version) =>
        this[stream].FirstOrDefault(recorded => recorded.Version == version)?.Event.Id;

    private List<RecordedJournalEvent> Events(JournalStreamId stream)
    {
        if (!_streams.TryGetValue(stream, out var events))
        {
            events = [];
            _streams.Add(stream, events);
        }

        return events;
    }
}
