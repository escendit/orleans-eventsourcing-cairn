// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Tests.Fakes;

using System.Runtime.CompilerServices;
using Escendit.Orleans.EventSourcing.Cairn.Journal;

/// <summary>
/// A journal store in memory, with the same conflict rule as the real one: an append succeeds only at the stream's
/// current version. It records every append it's asked for.
/// </summary>
internal sealed class InMemoryJournalStore : IJournalStore
{
    /// <summary>
    /// The time every appended event is recorded at.
    /// </summary>
    public static readonly DateTimeOffset RecordedAt = new(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);

    private readonly Dictionary<JournalStreamId, List<RecordedJournalEvent>> _streams = [];

    /// <summary>
    /// Gets every append the store was asked for, with its outcome.
    /// </summary>
    /// <value>The appends.</value>
    public List<(JournalStreamId Stream, int ExpectedVersion, IReadOnlyList<JournalEvent> Events, bool Result)> Appends { get; } = [];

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
