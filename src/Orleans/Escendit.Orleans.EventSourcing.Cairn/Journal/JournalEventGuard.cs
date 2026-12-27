// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Journal;

using System.Buffers;
using System.Text;

/// <summary>
/// Checks the arguments of a journal store at its boundary, so that what is stored round-trips unchanged.
/// </summary>
internal static class JournalEventGuard
{
    /// <summary>
    /// The most UTF-8 bytes an organization or an aggregate id may take, so that the journal's primary key index can
    /// always hold its row.
    /// </summary>
    public const int MaxKeyPartBytes = 256;

    /// <summary>
    /// What a text attribute may hold, beyond being storable.
    /// </summary>
    public enum TextRule
    {
        /// <summary>
        /// Anything storable.
        /// </summary>
        Any,

        /// <summary>
        /// No white space anywhere.
        /// </summary>
        NoWhiteSpace,

        /// <summary>
        /// Not empty or only white space.
        /// </summary>
        NotBlank,
    }

    /// <summary>
    /// Checks a stream: the aggregate type is set, and the organization and aggregate id are valid key parts (see
    /// <see cref="CheckOrganization"/>; an aggregate id may hold <c>/</c>).
    /// </summary>
    /// <param name="stream">The stream.</param>
    /// <exception cref="ArgumentException">A part of the stream is invalid.</exception>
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

        if (FindKeyPartProblem(stream.Organization, allowSlash: false) is { } organizationProblem)
        {
            throw new ArgumentException($"The stream's organization {organizationProblem}.", nameof(stream));
        }

        if (FindKeyPartProblem(stream.AggregateId, allowSlash: true) is { } aggregateIdProblem)
        {
            throw new ArgumentException($"The stream's aggregate id {aggregateIdProblem}.", nameof(stream));
        }
    }

    /// <summary>
    /// Checks an organization: it's set, it's text with a UTF-8 form (any script, no lone surrogate) of at most
    /// <see cref="MaxKeyPartBytes"/> bytes, and it holds no NUL and no <c>/</c>, which separates it from the aggregate
    /// id in the grain key.
    /// </summary>
    /// <param name="organization">The organization.</param>
    /// <exception cref="ArgumentException"><paramref name="organization"/> is invalid.</exception>
    public static void CheckOrganization(string organization)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(organization);
        if (FindKeyPartProblem(organization, allowSlash: false) is { } problem)
        {
            throw new ArgumentException($"The organization {problem}.", nameof(organization));
        }
    }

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

    /// <summary>
    /// Checks a snapshot write: the stream, and a snapshot at a version and of a state version from 1, with a state
    /// hash of text without white space, and some data.
    /// </summary>
    /// <param name="stream">The stream.</param>
    /// <param name="snapshot">The snapshot.</param>
    /// <exception cref="ArgumentException">An argument is invalid.</exception>
    public static void CheckSnapshot(JournalStreamId stream, JournalSnapshot snapshot)
    {
        CheckStream(stream);
        ArgumentNullException.ThrowIfNull(snapshot);
        if (FindSnapshotProblem(snapshot) is { } problem)
        {
            throw new ArgumentException($"The snapshot {problem}.", nameof(snapshot));
        }
    }

    /// <summary>
    /// Finds what makes a key part (an organization or an aggregate id) unstorable: a lone surrogate, a NUL, more than
    /// <see cref="MaxKeyPartBytes"/> bytes in UTF-8, or, unless allowed, a <c>/</c>.
    /// </summary>
    /// <param name="value">The key part.</param>
    /// <param name="allowSlash">Whether the part may hold a <c>/</c>, as an aggregate id may.</param>
    /// <returns>The problem, as a phrase such as <c>holds a NUL</c>, or <see langword="null"/>.</returns>
    public static string? FindKeyPartProblem(string value, bool allowSlash) =>
        FindTextProblem(value, allowSlash, MaxKeyPartBytes);

    /// <summary>
    /// Finds what makes a text attribute unstorable, or breaks its rule.
    /// </summary>
    /// <param name="value">The value.</param>
    /// <param name="rule">What it may hold, beyond being storable.</param>
    /// <returns>The problem, as a phrase such as <c>holds white space</c>, or <see langword="null"/>.</returns>
    public static string? FindTextAttributeProblem(string value, TextRule rule) =>
        FindTextProblem(value, allowSlash: true, maxBytes: long.MaxValue) switch
        {
            { } problem => problem,
            null when rule == TextRule.NoWhiteSpace && value.Any(char.IsWhiteSpace) => "holds white space",
            null when rule == TextRule.NotBlank && string.IsNullOrWhiteSpace(value) => "is empty or only white space",
            _ => null,
        };

    /// <summary>
    /// Finds what makes a CloudEvent <c>source</c> unusable: it must be set, storable, free of white space, and a
    /// URI-reference.
    /// </summary>
    /// <param name="source">The source.</param>
    /// <returns>The problem, as a phrase such as <c>holds white space</c>, or <see langword="null"/>.</returns>
    public static string? FindSourceProblem(string? source)
    {
        if (string.IsNullOrWhiteSpace(source))
        {
            return "is empty or only white space";
        }

        if (FindTextAttributeProblem(source, TextRule.NoWhiteSpace) is { } problem)
        {
            return problem;
        }

        return Uri.TryCreate(source, UriKind.RelativeOrAbsolute, out _)
            ? null
            : $"'{source}' isn't a URI-reference";
    }

    /// <summary>
    /// Finds what makes an event unstorable: a missing attribute, a time that wouldn't round-trip, or a text attribute
    /// that breaks its rule.
    /// </summary>
    /// <param name="event">The event.</param>
    /// <returns>The problem, as a phrase such as <c>has no Source</c>, or <see langword="null"/>.</returns>
    public static string? FindProblem(JournalEvent? @event) =>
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
            _ when FindTextAttributeProblem(@event) is { } textProblem => textProblem,
            _ => null,
        };

    // Every text attribute that's set must be storable in its text column; no length limit, as none of them is
    // indexed. On top of that, an attribute whose real values never hold white space (a type, an actor type, a URI,
    // a traceparent) holds none, and an actor id or a partition key isn't blank. The others (a media type with
    // parameters, a tracestate list) may hold white space.
    private static string? FindTextAttributeProblem(JournalEvent @event)
    {
        (string Name, string? Value, TextRule Rule)[] attributes =
        [
            (nameof(JournalEvent.Source), @event.Source, TextRule.NoWhiteSpace),
            (nameof(JournalEvent.Type), @event.Type, TextRule.NoWhiteSpace),
            (nameof(JournalEvent.DataContentType), @event.DataContentType, TextRule.Any),
            (nameof(JournalEvent.DataSchema), @event.DataSchema, TextRule.NoWhiteSpace),
            (nameof(JournalEvent.PartitionKey), @event.PartitionKey, TextRule.NotBlank),
            (nameof(JournalEvent.DataRef), @event.DataRef, TextRule.NoWhiteSpace),
            (nameof(JournalEvent.TraceParent), @event.TraceParent, TextRule.NoWhiteSpace),
            (nameof(JournalEvent.TraceState), @event.TraceState, TextRule.Any),
            (nameof(JournalEvent.AuthType), @event.AuthType, TextRule.NoWhiteSpace),
            (nameof(JournalEvent.AuthId), @event.AuthId, TextRule.NotBlank),
        ];
        foreach (var (name, value, rule) in attributes)
        {
            if (value is not null && FindTextAttributeProblem(value, rule) is { } problem)
            {
                return $"has a {name} that {problem}";
            }
        }

        return null;
    }

    // Walks the text by Unicode scalar value: a lone surrogate has no UTF-8 form, and PostgreSQL's text can't hold
    // a NUL. Any other character, in any script, is allowed.
    private static string? FindTextProblem(string value, bool allowSlash, long maxBytes)
    {
        var bytes = 0L;
        var rest = value.AsSpan();
        while (!rest.IsEmpty)
        {
            if (Rune.DecodeFromUtf16(rest, out var rune, out var consumed) != OperationStatus.Done)
            {
                return "holds a lone surrogate, so it has no UTF-8 form";
            }

            if (rune.Value == 0)
            {
                return "holds a NUL";
            }

            if (!allowSlash && rune.Value == '/')
            {
                return "holds a '/', which separates the organization from the aggregate id in the grain key";
            }

            bytes += rune.Utf8SequenceLength;
            rest = rest[consumed..];
        }

        return bytes > maxBytes ? $"is {bytes} bytes long in UTF-8, more than {maxBytes}" : null;
    }

    private static string Missing(string attribute) => $"has no {attribute}";

    private static string Unstorable(string attribute, DateTimeOffset value) =>
        $"has the {attribute} {value:O}, which must be in UTC (offset zero) and in whole microseconds, so it's stored "
        + "unchanged";

    // timestamptz keeps microseconds in UTC. A time with an offset or a fraction of a microsecond would come back
    // different, so it's rejected rather than silently changed.
    private static bool IsStorable(DateTimeOffset value) =>
        value.Offset == TimeSpan.Zero && value.Ticks % TimeSpan.TicksPerMicrosecond == 0;

    private static string? FindSnapshotProblem(JournalSnapshot snapshot)
    {
        if (snapshot.Version < 1)
        {
            return $"is at version {snapshot.Version}, not from 1";
        }

        if (snapshot.StateVersion < 1)
        {
            return $"has the state version {snapshot.StateVersion}, not from 1";
        }

        if (string.IsNullOrEmpty(snapshot.StateHash))
        {
            return "has no state hash";
        }

        if (FindTextAttributeProblem(snapshot.StateHash, TextRule.NoWhiteSpace) is { } hashProblem)
        {
            return $"has a state hash that {hashProblem}";
        }

        return snapshot.Data.IsEmpty ? "has no data" : null;
    }
}
