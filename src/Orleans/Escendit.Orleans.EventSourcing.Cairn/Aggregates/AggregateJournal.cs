// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Aggregates;

using System.Diagnostics;
using System.Runtime.CompilerServices;
using Escendit.Orleans.EventSourcing.Cairn.Diagnostics;
using Escendit.Orleans.EventSourcing.Cairn.Events;
using Escendit.Orleans.EventSourcing.Cairn.Hosting;
using Escendit.Orleans.EventSourcing.Cairn.Journal;
using Escendit.Orleans.EventSourcing.Cairn.Snapshots;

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
/// <param name="source">The silo's CloudEvent <c>source</c>, for the events of a call that doesn't set its own.</param>
/// <param name="telemetry">The spans, metrics, and logs of its appends and reads.</param>
/// <param name="snapshots">Its snapshot settings, or <see langword="null"/> when its aggregate type takes none.</param>
internal sealed class AggregateJournal<TState, TEvent>(
    JournalStreamId stream,
    EventRegistry registry,
    string source,
    JournalTelemetry telemetry,
    SnapshotSettings? snapshots = null)
    where TState : class, new()
    where TEvent : class, IJournalEvent
{
    /// <summary>
    /// The CloudEvent <c>datacontenttype</c> of every raised event: its data is UTF-8 JSON.
    /// </summary>
    public const string DataContentType = "application/json";

    // The events written when they were raised, so each is serialized once. Weak, so a raise that's dropped after a
    // lost conflict leaves nothing behind.
    private readonly ConditionalWeakTable<IJournalEnvelope<TEvent>, JournalEvent> _prepared = [];

    /// <summary>
    /// Gets the aggregate's stream.
    /// </summary>
    /// <value>The stream.</value>
    public JournalStreamId Stream => stream;

    /// <summary>
    /// Gets the aggregate type's snapshot settings.
    /// </summary>
    /// <value>The settings, or <see langword="null"/> when its aggregate type takes no snapshots.</value>
    public SnapshotSettings? Snapshots => snapshots;

    /// <summary>
    /// Creates the metadata of the events of one raise, and puts each event in an envelope of its exact registered
    /// type.
    /// </summary>
    /// <param name="events">The events the command decided on, in order.</param>
    /// <param name="timeProvider">The silo's clock.</param>
    /// <param name="ids">The silo's event id generator.</param>
    /// <param name="requestContext">Reads a value of the call's <c>RequestContext</c>.</param>
    /// <returns>The events in their envelopes.</returns>
    /// <exception cref="InvalidOperationException">
    /// An event's type isn't registered, or the request context can't be used (see
    /// <see cref="EnvelopeFactory.Create"/>).
    /// </exception>
    public IReadOnlyList<IJournalEnvelope<TEvent>> Envelop(
        IReadOnlyList<TEvent> events,
        TimeProvider timeProvider,
        IJournalEventIdGenerator ids,
        Func<string, object?> requestContext) =>
        EnvelopeFactory.Create(
            events,
            stream.Organization,
            source,
            timeProvider,
            ids,
            requestContext,
            (metadata, @event) => (IJournalEnvelope<TEvent>)registry.Envelop(metadata, @event));

    /// <summary>
    /// Writes a raised event as it's stored, and checks that the journal store will take it.
    /// </summary>
    /// <remarks>
    /// Run when the event is raised, before Orleans hands it to <c>ApplyUpdatesToStorage</c>: Orleans retries an
    /// exception from there without end, so a problem must surface here, as the command's failure.
    /// </remarks>
    /// <param name="envelope">The event with its metadata.</param>
    /// <returns>The event as it's stored.</returns>
    /// <exception cref="InvalidOperationException">
    /// The event belongs to another organization, its type isn't registered or can't be serialized, or the journal
    /// store would reject it.
    /// </exception>
    public JournalEvent Prepare(IJournalEnvelope<TEvent> envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        CheckOrganization(envelope);
        var serialized = registry.Serialize(envelope.Data);
        var @event = new JournalEvent
        {
            Id = envelope.Id,

            // An envelope Execute created always has its source; one built by hand without it stands for the silo's.
            Source = envelope.Source ?? source,
            Type = serialized.Type,
            DataContentType = DataContentType,
            DataSchema = serialized.DataSchema,
            Data = serialized.Data,
            CorrelationId = envelope.CorrelationId,
            CausationId = envelope.CausationId,
            TraceParent = envelope.TraceParent,
            TraceState = envelope.TraceState,
            AuthType = envelope.AuthType,
            AuthId = envelope.AuthId,
            OccurredAt = envelope.OccurredAt,
            RaisedAt = envelope.RaisedAt,
        };
        if (JournalEventGuard.FindProblem(@event) is { } problem)
        {
            throw new InvalidOperationException(
                $"The event {envelope.Data.GetType()} of the aggregate '{registry.AggregateType}' can't be stored: it "
                + $"{problem}.");
        }

        _prepared.AddOrUpdate(envelope, @event);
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
        IReadOnlyList<IJournalEnvelope<TEvent>> updates,
        int expectedVersion,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(updates);
        List<JournalEvent> events = [];
        foreach (var envelope in updates)
        {
            if (envelope is null)
            {
                throw new ArgumentNullException(nameof(updates), "An update is null.");
            }

            CheckOrganization(envelope);
            events.Add(_prepared.TryGetValue(envelope, out var prepared) ? prepared : Prepare(envelope));
        }

        return AppendCoreAsync(store, events, expectedVersion, cancellationToken);
    }

    /// <summary>
    /// Reads the stream, upcasts each event to its current shape, and folds it into a new state.
    /// </summary>
    /// <param name="store">The journal store.</param>
    /// <param name="apply">Folds one event, in its envelope, into the state.</param>
    /// <param name="reason">Why the state is read.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The version, the number of events, and the state.</returns>
    /// <exception cref="InvalidOperationException">
    /// A stored event can't be read (see <see cref="EventRegistry.Deserialize"/>), or the versions have a gap.
    /// </exception>
    public async Task<KeyValuePair<int, TState>> ReadAsync(
        IJournalStore store,
        Action<TState, IJournalEnvelope<TEvent>> apply,
        JournalReadReason reason,
        CancellationToken cancellationToken)
    {
        var read = await ReadAsync(store, null, apply, reason, cancellationToken);
        return new KeyValuePair<int, TState>(read.Version, read.State);
    }

    /// <summary>
    /// Reads the aggregate's state: from its snapshot and the events after it, when its aggregate type takes
    /// snapshots and the snapshot is usable, or else from every event. Each event is upcast to its current shape, put
    /// in an envelope of its exact registered type with the metadata stored with it, and folded into the state.
    /// </summary>
    /// <remarks>
    /// A snapshot is never upcast or repaired. One that's of another state, at an event that isn't stored, whose data
    /// isn't a state, or whose read fails, is ignored, and the stream is read from its first event. A failed journal
    /// read still throws.
    /// </remarks>
    /// <param name="store">The journal store.</param>
    /// <param name="snapshotStore">The snapshot store, or <see langword="null"/> to read every event.</param>
    /// <param name="apply">Folds one event, in its envelope, into the state.</param>
    /// <param name="reason">Why the state is read.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The version, the state, and the version of the snapshot it started from.</returns>
    /// <exception cref="InvalidOperationException">
    /// A stored event can't be read (see <see cref="EventRegistry.Deserialize"/>), or the versions have a gap.
    /// </exception>
    public async Task<AggregateRead<TState>> ReadAsync(
        IJournalStore store,
        IJournalSnapshotStore? snapshotStore,
        Action<TState, IJournalEnvelope<TEvent>> apply,
        JournalReadReason reason,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(apply);
        var operation = telemetry.StartRead(stream.AggregateType, reason);
        TState state;
        int snapshotVersion;
        var eventCount = 0;
        try
        {
            (state, snapshotVersion) = snapshots is not null && snapshotStore is not null
                ? await RestoreAsync(snapshotStore, snapshots, cancellationToken)
                : (new TState(), 0);
            var version = snapshotVersion;
            var events = snapshotVersion > 0
                ? snapshotStore!.ReadAfterAsync(stream, snapshotVersion, cancellationToken)
                : store.ReadAsync(stream, cancellationToken);
            await foreach (var recorded in events.WithCancellation(cancellationToken))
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
                apply(state, (IJournalEnvelope<TEvent>)registry.Envelop(ReadMetadata(recorded.Event), @event));
                version = recorded.Version;
                eventCount++;
            }
        }
        catch (Exception exception)
        {
            telemetry.FailRead(operation, exception);
            throw;
        }

        // Outside the try, so a read is reported once, as completed or as failed. The versions have no gap, so the
        // version is the snapshot's plus the number of events read after it.
        telemetry.CompleteRead(operation, eventCount, fromSnapshot: snapshotVersion > 0);
        return new AggregateRead<TState>(
            snapshotVersion + eventCount,
            state,
            snapshotVersion,
            operation.Activity?.Context ?? default);
    }

    /// <summary>
    /// Writes a state as a snapshot of the aggregate at a version.
    /// </summary>
    /// <param name="state">The confirmed state.</param>
    /// <param name="version">The confirmed version the state is at.</param>
    /// <returns>The snapshot, with the build's state version and state hash.</returns>
    /// <exception cref="InvalidOperationException">The aggregate type takes no snapshots.</exception>
    public JournalSnapshot CreateSnapshot(TState state, int version)
    {
        ArgumentNullException.ThrowIfNull(state);
        var settings = snapshots ?? throw new InvalidOperationException(
            $"The aggregate type '{stream.AggregateType}' takes no snapshots.");
        return new JournalSnapshot(version, settings.StateVersion, settings.StateHash, settings.Serialize(state));
    }

    /// <summary>
    /// Writes a snapshot of the aggregate now, and waits for it. A write that fails, or a state that can't be
    /// serialized, is logged and never thrown: the events are stored already.
    /// </summary>
    /// <param name="store">The snapshot store.</param>
    /// <param name="state">The confirmed state, serialized before this returns its task.</param>
    /// <param name="version">The confirmed version the state is at.</param>
    /// <param name="reason">Why it's written: after a command, or on the grain's request.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>
    /// <see langword="true"/> if the store answered: it wrote the snapshot, had it or a later one already, or has no
    /// event at its version; <see langword="false"/> if the write failed.
    /// </returns>
    public Task<bool> WriteSnapshotAsync(
        IJournalSnapshotStore store,
        TState state,
        int version,
        SnapshotWriteReason reason,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(store);
        JournalSnapshot snapshot;
        try
        {
            // Now, on the grain's scheduler, before a later call can change the state: the JSON is the copy.
            snapshot = CreateSnapshot(state, version);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // Any exception, not only a JsonException: a custom converter in the state can throw its own, such as a
            // FormatException, which System.Text.Json doesn't wrap. A snapshot never fails the command.
            telemetry.SnapshotSerializationFailed(stream.AggregateType, reason, exception);
            return Task.FromResult(false);
        }

        return WriteSnapshotCoreAsync(store, snapshot, reason, cancellationToken);
    }

    /// <summary>
    /// Queues a snapshot of the aggregate to be written in the background, and doesn't wait for it. A state that
    /// can't be serialized is logged, and nothing is queued.
    /// </summary>
    /// <param name="writer">The silo's queue of background snapshot writes.</param>
    /// <param name="store">The snapshot store.</param>
    /// <param name="state">The confirmed state, serialized before this returns.</param>
    /// <param name="version">The confirmed version the state is at.</param>
    /// <param name="read">The span of the read that queues it, which the write's span links to; or the default.</param>
    /// <returns>The queued write, or <see langword="null"/> when the state couldn't be serialized.</returns>
    public QueuedSnapshot? QueueSnapshot(
        JournalSnapshotWriter writer,
        IJournalSnapshotStore store,
        TState state,
        int version,
        ActivityContext read = default)
    {
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(store);
        try
        {
            return writer.Enqueue(store, stream, CreateSnapshot(state, version), read);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            telemetry.SnapshotSerializationFailed(stream.AggregateType, SnapshotWriteReason.Read, exception);
            return null;
        }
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

    private async Task<bool> WriteSnapshotCoreAsync(
        IJournalSnapshotStore store,
        JournalSnapshot snapshot,
        SnapshotWriteReason reason,
        CancellationToken cancellationToken)
    {
        var operation = telemetry.StartSnapshotWrite(stream.AggregateType, reason);
        try
        {
            await store.WriteSnapshotAsync(stream, snapshot, cancellationToken);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            // Never the command's failure: its events are stored, and the next read or command tries again.
            telemetry.FailSnapshotWrite(operation, exception);
            return false;
        }

        // Outside the try, so a write is reported once, as answered or as failed.
        telemetry.CompleteSnapshotWrite(operation);
        return true;
    }

    // The state the read starts from: the snapshot's, or a new state at version 0 when there's none to use.
    private async Task<(TState State, int Version)> RestoreAsync(
        IJournalSnapshotStore snapshotStore,
        SnapshotSettings settings,
        CancellationToken cancellationToken)
    {
        var operation = telemetry.StartSnapshotRead(stream.AggregateType);
        JournalSnapshotRead read;
        try
        {
            read = await snapshotStore.ReadSnapshotAsync(
                stream,
                settings.StateVersion,
                settings.StateHash,
                cancellationToken);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            // The snapshot is read with its own statement, so the journal can answer the read without it.
            telemetry.CompleteSnapshotRead(operation, SnapshotReadOutcome.Failed, exception);
            return (new TState(), 0);
        }
        catch (Exception exception)
        {
            // The read is cancelled, so it fails with the snapshot's; the span ends here, not with the read's.
            telemetry.CompleteSnapshotRead(operation, SnapshotReadOutcome.Cancelled, exception);
            throw;
        }

        if (read is not { Status: JournalSnapshotStatus.Usable, Snapshot: { } snapshot })
        {
            var ignored = read.Status switch
            {
                JournalSnapshotStatus.StateMismatch => SnapshotReadOutcome.StateMismatch,
                JournalSnapshotStatus.EventMismatch => SnapshotReadOutcome.EventMismatch,
                _ => SnapshotReadOutcome.Missing,
            };
            telemetry.CompleteSnapshotRead(operation, ignored);
            return (new TState(), 0);
        }

        Exception? error = null;
        try
        {
            if (settings.Deserialize(snapshot.Data) is TState state)
            {
                telemetry.CompleteSnapshotRead(operation, SnapshotReadOutcome.Used);
                return (state, snapshot.Version);
            }
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // Any exception, as a custom converter can throw its own: a read that threw would be retried by Orleans
            // without end, and the journal can answer it alone.
            error = exception;
        }

        telemetry.CompleteSnapshotRead(operation, SnapshotReadOutcome.Unreadable, error);
        return (new TState(), 0);
    }

    private void CheckOrganization(IJournalEnvelope<TEvent> envelope)
    {
        if (!string.Equals(envelope.Organization, stream.Organization, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"The event {envelope.Data.GetType()} was raised for the organization '{envelope.Organization}', "
                + $"not for the aggregate's: {Describe()}.");
        }
    }

    // A stored event's metadata, as it was when the event was raised: the stream holds its organization.
    private EnvelopeMetadata ReadMetadata(JournalEvent stored) =>
        new(
            stored.Id,
            stream.Organization,
            stored.Source,
            stored.OccurredAt,
            stored.RaisedAt,
            stored.AuthType,
            stored.AuthId,
            stored.CorrelationId,
            stored.CausationId,
            stored.TraceParent,
            stored.TraceState);

    private string Describe() => $"'{stream.AggregateType}' '{stream.Organization}/{stream.AggregateId}'";
}
