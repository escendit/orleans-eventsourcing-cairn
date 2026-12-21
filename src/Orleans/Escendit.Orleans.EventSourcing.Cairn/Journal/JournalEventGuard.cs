// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Journal;

/// <summary>
/// Checks the arguments of a journal store at its boundary, so that what is stored round-trips unchanged.
/// </summary>
internal static class JournalEventGuard
{
    /// <summary>
    /// Checks a stream: the aggregate type, organization, and aggregate id are set.
    /// </summary>
    /// <param name="stream">The stream.</param>
    /// <exception cref="ArgumentException">A part of the stream is empty or white space.</exception>
    public static void CheckStream(JournalStreamId stream)
    {
        if (string.IsNullOrWhiteSpace(stream.AggregateType)
            || string.IsNullOrWhiteSpace(stream.Organization)
            || string.IsNullOrWhiteSpace(stream.AggregateId))
        {
            throw new ArgumentException(
                "The stream's aggregate type, organization, and aggregate id must all be set.",
                nameof(stream));
        }
    }

    /// <summary>
    /// Checks an organization: it's set.
    /// </summary>
    /// <param name="organization">The organization.</param>
    /// <exception cref="ArgumentException"><paramref name="organization"/> is empty or white space.</exception>
    public static void CheckOrganization(string organization) =>
        ArgumentException.ThrowIfNullOrWhiteSpace(organization);

    /// <summary>
    /// Checks an append: the stream, the expected version, and every event.
    /// </summary>
    /// <param name="stream">The stream.</param>
    /// <param name="expectedVersion">The aggregate's current version.</param>
    /// <param name="events">The events.</param>
    /// <exception cref="ArgumentException">An argument is invalid.</exception>
    public static void CheckAppend(JournalStreamId stream, int expectedVersion, IReadOnlyList<JournalEvent> events)
    {
        CheckStream(stream);
        ArgumentNullException.ThrowIfNull(events);
        ArgumentOutOfRangeException.ThrowIfNegative(expectedVersion);
        if (events.Count == 0)
        {
            throw new ArgumentException("An append needs at least one event.", nameof(events));
        }

        ArgumentOutOfRangeException.ThrowIfGreaterThan(expectedVersion, int.MaxValue - events.Count);
        for (var i = 0; i < events.Count; i++)
        {
            if (FindProblem(events[i]) is { } problem)
            {
                throw new ArgumentException($"The event at index {i} {problem}.", nameof(events));
            }
        }
    }

    private static string? FindProblem(JournalEvent? @event) =>
        @event switch
        {
            null => "is null",
            _ when @event.Id == Guid.Empty => Missing(nameof(JournalEvent.Id)),
            _ when string.IsNullOrEmpty(@event.Source) => Missing(nameof(JournalEvent.Source)),
            _ when string.IsNullOrEmpty(@event.Type) => Missing(nameof(JournalEvent.Type)),
            _ when string.IsNullOrEmpty(@event.DataContentType) => Missing(nameof(JournalEvent.DataContentType)),
            _ when string.IsNullOrEmpty(@event.AuthType) => Missing(nameof(JournalEvent.AuthType)),
            _ when string.IsNullOrEmpty(@event.AuthId) => Missing(nameof(JournalEvent.AuthId)),
            _ when !IsStorable(@event.OccurredAt) => Unstorable(nameof(JournalEvent.OccurredAt), @event.OccurredAt),
            _ when !IsStorable(@event.RaisedAt) => Unstorable(nameof(JournalEvent.RaisedAt), @event.RaisedAt),
            _ => null,
        };

    private static string Missing(string attribute) => $"has no {attribute}";

    private static string Unstorable(string attribute, DateTimeOffset value) =>
        $"has the {attribute} {value:O}, which must be in UTC (offset zero) and in whole microseconds, so it's stored "
        + "unchanged";

    // timestamptz keeps microseconds in UTC. A time with an offset or a fraction of a microsecond would come back
    // different, so it's rejected rather than silently changed.
    private static bool IsStorable(DateTimeOffset value) =>
        value.Offset == TimeSpan.Zero && value.Ticks % TimeSpan.TicksPerMicrosecond == 0;
}
