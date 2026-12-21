// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Aggregates;

using Escendit.Orleans.EventSourcing.Cairn.Journal;

/// <summary>
/// Creates the metadata of the events a command decided on, once, when they're raised.
/// </summary>
internal static class RecordedFactory
{
    /// <summary>
    /// Creates the metadata of the events of one raise.
    /// </summary>
    /// <remarks>
    /// The clock is read once: every event of the raise was raised, and occurred, at that time, in UTC and truncated to
    /// whole microseconds so it round-trips through <c>timestamptz</c>. Each event gets an id of its own.
    /// </remarks>
    /// <typeparam name="TEvent">The aggregate's event base type.</typeparam>
    /// <param name="events">The events, in order.</param>
    /// <param name="organization">The organization, from the grain key.</param>
    /// <param name="timeProvider">The silo's clock.</param>
    /// <param name="ids">The silo's event id generator.</param>
    /// <param name="requestContext">Reads a value of the call's <c>RequestContext</c>.</param>
    /// <returns>The events with their metadata.</returns>
    /// <exception cref="ArgumentException">An event is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">
    /// The request context has no actor, or a correlation or causation id that isn't a <see cref="Guid"/> (see
    /// <see cref="JournalRequestContext"/>). A trace context that can't be stored is dropped instead.
    /// </exception>
    public static IReadOnlyList<Recorded<TEvent>> Create<TEvent>(
        IReadOnlyList<TEvent> events,
        string organization,
        TimeProvider timeProvider,
        IJournalEventIdGenerator ids,
        Func<string, object?> requestContext)
        where TEvent : class, IJournalEvent
    {
        ArgumentNullException.ThrowIfNull(events);
        ArgumentNullException.ThrowIfNull(organization);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(ids);
        ArgumentNullException.ThrowIfNull(requestContext);
        if (events.Any(@event => @event is null))
        {
            throw new ArgumentException("The command returned a null event.", nameof(events));
        }

        var (authType, authId) = ReadActor(requestContext);
        var correlationId = ReadGuid(requestContext, JournalRequestContext.CorrelationId);
        var causationId = ReadGuid(requestContext, JournalRequestContext.CausationId);
        var (traceParent, traceState) = ReadTraceContext(requestContext);
        var now = ToStoredTime(timeProvider.GetUtcNow());

        return
        [
            .. events.Select(@event => new Recorded<TEvent>
            {
                Event = @event,
                Id = ids.NewId(now),
                Organization = organization,
                OccurredAt = now,
                RaisedAt = now,
                AuthType = authType,
                AuthId = authId,
                CorrelationId = correlationId,
                CausationId = causationId,
                TraceParent = traceParent,
                TraceState = traceState,
            }),
        ];
    }

    // timestamptz keeps microseconds in UTC, so a time is stored as exactly that.
    private static DateTimeOffset ToStoredTime(DateTimeOffset time)
    {
        var ticks = time.UtcTicks;
        return new DateTimeOffset(ticks - (ticks % TimeSpan.TicksPerMicrosecond), TimeSpan.Zero);
    }

    private static (string AuthType, string AuthId) ReadActor(Func<string, object?> requestContext)
    {
        if (requestContext(JournalRequestContext.AuthType) is string authType
            && requestContext(JournalRequestContext.AuthId) is string authId
            && !string.IsNullOrWhiteSpace(authType)
            && !string.IsNullOrWhiteSpace(authId))
        {
            return (authType, authId);
        }

        throw new InvalidOperationException(
            $"The command has no actor: the RequestContext must hold '{JournalRequestContext.AuthType}' and "
            + $"'{JournalRequestContext.AuthId}' as strings that aren't blank. Call "
            + $"{nameof(JournalRequestContext)}.{nameof(JournalRequestContext.SetActor)} before calling the grain.");
    }

    private static Guid? ReadGuid(Func<string, object?> requestContext, string key) =>
        requestContext(key) switch
        {
            null => null,
            Guid guid => guid,
            string text when Guid.TryParse(text, out var parsed) => parsed,
            _ => throw new InvalidOperationException(
                $"The RequestContext value '{key}' must be a Guid, or a string that holds one."),
        };

    // The trace context is optional, so a value that can't be stored is dropped instead of failing the command. A
    // trace state means nothing without its trace parent (W3C Trace Context), so it goes with it.
    private static (string? TraceParent, string? TraceState) ReadTraceContext(Func<string, object?> requestContext)
    {
        var traceParent = ReadTraceValue(
            requestContext,
            JournalRequestContext.TraceParent,
            JournalEventGuard.TextRule.NoWhiteSpace);
        return traceParent is null
            ? (null, null)
            : (traceParent,
                ReadTraceValue(requestContext, JournalRequestContext.TraceState, JournalEventGuard.TextRule.Any));
    }

    private static string? ReadTraceValue(
        Func<string, object?> requestContext,
        string key,
        JournalEventGuard.TextRule rule) =>
        requestContext(key) is string text && JournalEventGuard.FindTextAttributeProblem(text, rule) is null
            ? text
            : null;
}
