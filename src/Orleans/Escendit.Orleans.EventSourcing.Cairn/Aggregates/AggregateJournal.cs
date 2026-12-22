// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Aggregates;

using System.Runtime.CompilerServices;
using Escendit.Orleans.EventSourcing.Cairn.Diagnostics;
using Escendit.Orleans.EventSourcing.Cairn.Events;
using Escendit.Orleans.EventSourcing.Cairn.Journal;

/// <summary>
/// One aggregate's events in the journal: how its raised events are written, and how its stored events are read,
/// upcast, and folded into its state.
/// </summary>
/// <remarks>
/// One per activation. Not thread-safe, as nothing on the grain's scheduler needs it to be.
/// </remarks>
/// <typeparam name="TState">The aggregate's state.</typeparam>
/// <typeparam name="TEvent">The aggregate's event base type.</typeparam>
/// <param name="stream">The aggregate's stream.</param>
/// <param name="registry">The aggregate's event registry.</param>
/// <param name="source">The CloudEvent <c>source</c> of the events it raises.</param>
/// <param name="telemetry">The spans, metrics, and logs of its appends and reads.</param>
internal sealed class AggregateJournal<TState, TEvent>(
    JournalStreamId stream,
    EventRegistry registry,
    string source,
    JournalTelemetry telemetry)
    where TState : class, new()
    where TEvent : class, IJournalEvent
{
    /// <summary>
    /// The CloudEvent <c>datacontenttype</c> of every raised event: its data is UTF-8 JSON.
    /// </summary>
    public const string DataContentType = "application/json";

    // The events written when they were raised, so each is serialized once. Weak, so a raise that's dropped after a
    // lost conflict leaves nothing behind.
    private readonly ConditionalWeakTable<Recorded<TEvent>, JournalEvent> _prepared = [];

    /// <summary>
    /// Gets the aggregate's stream.
    /// </summary>
    /// <value>The stream.</value>
    public JournalStreamId Stream => stream;

    /// <summary>
    /// Writes a raised event as it's stored, and checks that the journal store will take it.
    /// </summary>
    /// <remarks>
    /// Run when the event is raised, before Orleans hands it to <c>ApplyUpdatesToStorage</c>: Orleans retries an
    /// exception from there without end, so a problem must surface here, as the command's failure.
    /// </remarks>
    /// <param name="recorded">The event with its metadata.</param>
    /// <returns>The event as it's stored.</returns>
    /// <exception cref="InvalidOperationException">
    /// The event belongs to another organization, its type isn't registered or can't be serialized, or the journal
    /// store would reject it.
    /// </exception>
    public JournalEvent Prepare(Recorded<TEvent> recorded)
    {
        ArgumentNullException.ThrowIfNull(recorded);
        CheckOrganization(recorded);
        var serialized = registry.Serialize(recorded.Event);
        var @event = new JournalEvent
        {
            Id = recorded.Id,
            Source = source,
            Type = serialized.Type,
            DataContentType = DataContentType,
            DataSchema = serialized.DataSchema,
            Data = serialized.Data,
            CorrelationId = recorded.CorrelationId,
            CausationId = recorded.CausationId,
            TraceParent = recorded.TraceParent,
            TraceState = recorded.TraceState,
            AuthType = recorded.AuthType,
            AuthId = recorded.AuthId,
            OccurredAt = recorded.OccurredAt,
            RaisedAt = recorded.RaisedAt,
        };
        if (JournalEventGuard.FindProblem(@event) is { } problem)
        {
            throw new InvalidOperationException(
                $"The event {recorded.Event.GetType()} of the aggregate '{registry.AggregateType}' can't be stored: it "
                + $"{problem}.");
        }

        _prepared.AddOrUpdate(recorded, @event);
        return @event;
    }

    /// <summary>
    /// Appends raised events to the stream, as they were written when they were raised.
    /// </summary>
    /// <param name="store">The journal store.</param>
    /// <param name="updates">The events with their metadata.</param>
    /// <param name="expectedVersion">The aggregate's version before them.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><see langword="false"/> if another writer appended first; nothing was stored then.</returns>
    /// <exception cref="InvalidOperationException">An event can't be stored (see <see cref="Prepare"/>).</exception>
    /// <remarks>
    /// Only the store's append is traced, timed, and counted: an event that can't be stored fails the command before
    /// it reaches the store.
    /// </remarks>
    public Task<bool> AppendAsync(
        IJournalStore store,
        IReadOnlyList<Recorded<TEvent>> updates,
        int expectedVersion,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(updates);
        List<JournalEvent> events = [];
        foreach (var recorded in updates)
        {
            if (recorded is null)
            {
                throw new ArgumentNullException(nameof(updates), "An update is null.");
            }

            CheckOrganization(recorded);
            events.Add(_prepared.TryGetValue(recorded, out var prepared) ? prepared : Prepare(recorded));
        }

        return AppendCoreAsync(store, events, expectedVersion, cancellationToken);
    }

    /// <summary>
    /// Reads the stream, upcasts each event to its current shape, and folds it into a new state.
    /// </summary>
    /// <param name="store">The journal store.</param>
    /// <param name="apply">Folds one event into the state.</param>
    /// <param name="reason">Why the state is read.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The version, the number of events, and the state.</returns>
    /// <exception cref="InvalidOperationException">
    /// A stored event can't be read (see <see cref="EventRegistry.Deserialize"/>), or the versions have a gap.
    /// </exception>
    public async Task<KeyValuePair<int, TState>> ReadAsync(
        IJournalStore store,
        Action<TState, TEvent> apply,
        JournalReadReason reason,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(apply);
        var operation = telemetry.StartRead(stream.AggregateType, reason);
        var state = new TState();
        var version = 0;
        try
        {
            await foreach (var recorded in store.ReadAsync(stream, cancellationToken))
            {
                if (recorded.Version != version + 1)
                {
                    throw new InvalidOperationException(
                        $"The stream {Describe()} has version {recorded.Version} after version {version}: a gap.");
                }

                var @event = registry.Deserialize(recorded.Event.Type, recorded.Event.Data) as TEvent
                    ?? throw new InvalidOperationException(
                        $"The stored event of type '{recorded.Event.Type}' in the stream {Describe()} isn't a "
                        + $"{typeof(TEvent)}.");
                apply(state, @event);
                version = recorded.Version;
            }
        }
        catch (Exception exception)
        {
            telemetry.FailRead(operation, exception);
            throw;
        }

        // Outside the try, so a read is reported once, as completed or as failed. The versions have no gap, so the
        // version is the number of events read.
        telemetry.CompleteRead(operation, version);
        return new KeyValuePair<int, TState>(version, state);
    }

    /// <summary>
    /// Reports a command that lost a conflict on each of its attempts.
    /// </summary>
    /// <param name="attempts">The number of attempts.</param>
    public void ReportConflictsExhausted(int attempts) =>
        telemetry.ConflictsExhausted(stream.AggregateType, attempts);

    private async Task<bool> AppendCoreAsync(
        IJournalStore store,
        List<JournalEvent> events,
        int expectedVersion,
        CancellationToken cancellationToken)
    {
        var operation = telemetry.StartAppend(stream.AggregateType, events.Count);
        bool appended;
        try
        {
            appended = await store.AppendAsync(stream, expectedVersion, events, cancellationToken);
        }
        catch (Exception exception)
        {
            telemetry.FailAppend(operation, exception);
            throw;
        }

        // Outside the try, so an append is reported once, as answered or as failed.
        telemetry.CompleteAppend(operation, events.Count, expectedVersion, appended);
        return appended;
    }

    private void CheckOrganization(Recorded<TEvent> recorded)
    {
        if (!string.Equals(recorded.Organization, stream.Organization, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"The event {recorded.Event.GetType()} was raised for the organization '{recorded.Organization}', "
                + $"not for the aggregate's: {Describe()}.");
        }
    }

    private string Describe() => $"'{stream.AggregateType}' '{stream.Organization}/{stream.AggregateId}'";
}
