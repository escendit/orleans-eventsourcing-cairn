// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn;

using Escendit.Orleans.EventSourcing.Cairn.Aggregates;
using Escendit.Orleans.EventSourcing.Cairn.Diagnostics;
using Escendit.Orleans.EventSourcing.Cairn.Events;
using Escendit.Orleans.EventSourcing.Cairn.Hosting;
using Escendit.Orleans.EventSourcing.Cairn.Journal;
using Escendit.Orleans.EventSourcing.Cairn.Snapshots;
using global::Orleans;
using global::Orleans.EventSourcing;
using global::Orleans.EventSourcing.CustomStorage;
using global::Orleans.Runtime;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

/// <summary>
/// The base class of a journaled grain whose events are stored in the journal: an aggregate. It runs commands with
/// conditional raises, creates each event's metadata, and implements <c>ICustomStorageInterface</c> for the
/// <c>CustomStorage</c> log-consistency provider. Its log holds each event in an <see cref="IJournalEnvelope{TEvent}"/>,
/// with its metadata.
/// </summary>
/// <remarks>
/// <para>
/// Name the aggregate type with <see cref="AggregateAttribute"/>, the log-consistency provider with
/// <c>[LogConsistencyProvider]</c>, and register the grain's events with <c>AddJournalAggregate&lt;TGrain&gt;</c>.
/// The grain key is <c>&lt;organization&gt;/&lt;aggregate-id&gt;</c>; a key without an organization fails the
/// activation.
/// </para>
/// <para>
/// The same grain runs under <c>CustomStorage</c>, where its events are read from and appended to the journal, and
/// under <c>LogStorage</c>, where Orleans keeps its log in grain storage and never calls the journal. Under
/// <c>LogStorage</c>, stored events aren't upcast.
/// </para>
/// <para>
/// The state folds the events: give it a public <c>Apply</c> method for each event, taking the event, or its
/// <see cref="IJournalEnvelope{TEvent}"/> to use its metadata, or one for a base type of several events. Declare the
/// grain <c>partial</c>, and the Cairn source generator writes its <see cref="Apply"/>, which calls the state's most
/// specific <c>Apply</c> for each event; a missing or ambiguous one fails the build. Or override
/// <see cref="Apply"/> yourself.
/// </para>
/// <para>
/// With snapshots on (<c>WithSnapshots</c>), an activation reads its aggregate's latest usable snapshot and only the
/// events after it. The grain takes a snapshot of its confirmed state when it's at least <c>every</c> events past its
/// last one: after a command, awaited, and after a read, in the background. <see cref="TakeSnapshot"/> takes one on
/// request. Under <c>LogStorage</c>, snapshots don't apply, and none of this runs.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// [Aggregate("sales.order")]
/// [LogConsistencyProvider(ProviderName = "Journal")]
/// public sealed partial class OrderGrain : JournaledAggregate&lt;OrderState, OrderEvent&gt;, IOrderGrain
/// {
///     public Task Place(PlaceOrder command) =>
///         Execute(state => state.Placed ? throw new OrderAlreadyPlacedException() : [new OrderPlaced(command.Lines)]);
/// }
///
/// public sealed class OrderState
/// {
///     public bool Placed { get; set; }
///
///     public DateTimeOffset? PlacedAt { get; set; }
///
///     public void Apply(IJournalEnvelope&lt;OrderPlaced&gt; placed)
///     {
///         Placed = true;
///         PlacedAt = placed.OccurredAt;
///     }
/// }
/// </code>
/// </example>
/// <typeparam name="TState">The aggregate's state.</typeparam>
/// <typeparam name="TEvent">The aggregate's event base type, which every event of the aggregate derives from.</typeparam>
public abstract class JournaledAggregate<TState, TEvent>
    : JournaledGrain<TState, IJournalEnvelope<TEvent>>, ICustomStorageInterface<TState, IJournalEnvelope<TEvent>>
    where TState : class, new()
    where TEvent : class, IJournalEvent
{
    private AggregateKey? _key;
    private AggregateJournal<TState, TEvent>? _journal;
    private bool _stateLoaded;
    private SnapshotTracker? _snapshots;

    /// <summary>
    /// Gets the organization the aggregate belongs to, from its grain key.
    /// </summary>
    /// <value>The organization, such as <c>org-01</c>.</value>
    protected string Organization => Key.Organization;

    /// <summary>
    /// Gets the aggregate's id within its organization, from its grain key.
    /// </summary>
    /// <value>The aggregate id.</value>
    protected string AggregateId => Key.AggregateId;

    private AggregateKey Key => _key ??= AggregateKey.Parse(this.GetPrimaryKeyString());

    private AggregateJournal<TState, TEvent> Journal => _journal ??= CreateJournal();

    /// <inheritdoc />
    public override void Participate(IGrainLifecycle lifecycle)
    {
        ArgumentNullException.ThrowIfNull(lifecycle);
        base.Participate(lifecycle);

        // Before the log-consistency provider sets up and reads the state: Orleans retries a failed read without end,
        // so an invalid key must fail the activation first.
        lifecycle.Subscribe<JournaledAggregate<TState, TEvent>>(GrainLifecycleStage.SetupState - 1, CheckActivation);
    }

    /// <summary>
    /// Reads the aggregate's events from the journal, upcasts them, and folds them into a new state. With snapshots
    /// on, the read starts from the aggregate's snapshot, when it's usable, and reads only the events after it.
    /// </summary>
    /// <remarks>
    /// Called by the <c>CustomStorage</c> log-consistency provider; grain code never calls it.
    /// </remarks>
    /// <returns>The aggregate's version and state.</returns>
    public async Task<KeyValuePair<int, TState>> ReadStateFromStorage()
    {
        // Until the state is loaded once, a read is the activation's; every read after it reloads.
        var reason = _stateLoaded ? JournalReadReason.Reload : JournalReadReason.Activation;
        var snapshotStore = Journal.Snapshots is null ? null : GetSnapshotStore();
        var read = await Journal.ReadAsync(GetStore(), snapshotStore, Apply, reason, CancellationToken.None);
        _stateLoaded = true;
        if (Journal.Snapshots is { } settings && snapshotStore is not null)
        {
            // A read that replayed at least every events heals itself in the background, from the state it just
            // folded, so the request never waits for the write. The state is serialized now, before it's returned.
            var snapshots = _snapshots ??= new SnapshotTracker();
            snapshots.Read(read.SnapshotVersion);
            if (snapshots.IsDue(read.Version, settings.Every)
                && Journal.QueueSnapshot(GetSnapshotWriter(), snapshotStore, read.State, read.Version, read.Trace) is { } queued)
            {
                snapshots.Pending(queued);
            }
        }

        return new KeyValuePair<int, TState>(read.Version, read.State);
    }

    /// <summary>
    /// Appends raised events to the journal, after the aggregate's version.
    /// </summary>
    /// <remarks>
    /// Called by the <c>CustomStorage</c> log-consistency provider; grain code never calls it, but raises events with
    /// <see cref="Execute"/>.
    /// </remarks>
    /// <param name="updates">The events in their envelopes.</param>
    /// <param name="expectedVersion">The aggregate's version before them.</param>
    /// <returns><see langword="false"/> if another writer appended first; nothing was stored then.</returns>
    public Task<bool> ApplyUpdatesToStorage(IReadOnlyList<IJournalEnvelope<TEvent>> updates, int expectedVersion) =>
        Journal.AppendAsync(GetStore(), updates, expectedVersion, CancellationToken.None);

    /// <summary>
    /// Not supported: a journal aggregate's events are never cleared by the grain.
    /// </summary>
    /// <remarks>
    /// Erase an organization's events with <see cref="IJournalEraser"/>.
    /// </remarks>
    /// <returns>Never returns.</returns>
    /// <exception cref="NotSupportedException">Always.</exception>
    public Task ClearStoredState() =>
        throw new NotSupportedException(
            "A journal aggregate's events are never cleared by the grain. Erase an organization's events with "
            + $"{nameof(IJournalEraser)}.");

    /// <summary>
    /// Runs a command: decides on the current state, and raises the decided events conditionally. When another writer
    /// appended first, the state is reloaded and the command decides again on it, so its rules are checked against
    /// what's stored.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The decision is pure: no I/O, clock, or id generation. It returns the events to raise (none to raise nothing),
    /// or throws to reject the command; the exception reaches the caller and nothing is raised.
    /// </para>
    /// <para>
    /// Each event's metadata is created when it's raised: its id, the raise time, the organization, and the actor,
    /// source, correlation, causation, and trace context from the call's <c>RequestContext</c> (see
    /// <see cref="JournalRequestContext"/>). A call without an actor is rejected.
    /// </para>
    /// </remarks>
    /// <param name="decide">The command's decision, from the current state to the events to raise.</param>
    /// <returns>A task that completes when the events are stored, or when there are none.</returns>
    /// <exception cref="AggregateConflictException">
    /// The command lost a conflict on each of <see cref="EventJournalOptions.MaxExecuteAttempts"/> attempts.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// The call has no actor, or an event can't be stored, such as one whose type isn't registered.
    /// </exception>
    protected Task Execute(Func<TState, TEvent[]> decide)
    {
        ArgumentNullException.ThrowIfNull(decide);
        var ids = ServiceProvider.GetService<IJournalEventIdGenerator>() ?? throw NotRegistered("AddEventJournal");
        var timeProvider = ServiceProvider.GetRequiredService<TimeProvider>();
        var options = ServiceProvider.GetRequiredService<IOptions<EventJournalOptions>>().Value;
        return ExecuteCoreAsync(ConditionalExecution.RunAsync<TState, TEvent, IJournalEnvelope<TEvent>>(
            () => State,
            decide,
            events => Record(events, timeProvider, ids),
            envelopes => RaiseConditionalEvents(envelopes),
            RefreshNow,
            options.MaxExecuteAttempts));
    }

    /// <summary>
    /// Takes a snapshot of the confirmed state now, if it's past the last snapshot's version, and waits for it to be
    /// written. It counts as the last snapshot for <c>every</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// For a moment <c>every</c> can't see, such as after a command that closes the aggregate, or before a known quiet
    /// period. A failed write is logged and never thrown: the events are stored already.
    /// </para>
    /// <para>
    /// Where snapshots don't apply, it completes and does nothing: when the aggregate type takes none, and under
    /// <c>LogStorage</c>. So grain code that calls it runs the same under both providers.
    /// </para>
    /// </remarks>
    /// <returns>A task that completes when the snapshot is written, or when there's none to write.</returns>
    protected Task TakeSnapshot()
    {
        // Under LogStorage, Orleans never reads the state from storage, so it's never loaded here.
        if (!_stateLoaded || _snapshots is not { } snapshots || !snapshots.IsAhead(Version))
        {
            return Task.CompletedTask;
        }

        return WriteSnapshotAsync(snapshots, SnapshotWriteReason.Request);
    }

    /// <summary>
    /// Folds an event, in its envelope, into the state.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Pure and total: it changes only the state, and never throws for an event that was raised. It runs when an event
    /// is stored and when the aggregate is read back, with every stored event upcast to its current shape and in an
    /// envelope of its exact registered type, with the metadata it was raised with.
    /// </para>
    /// <para>
    /// The Cairn source generator writes it for a <c>partial</c> grain, from its state's <c>Apply</c> methods. A grain
    /// that overrides it itself dispatches every event on its own.
    /// </para>
    /// </remarks>
    /// <param name="state">The state.</param>
    /// <param name="envelope">The event, with its metadata.</param>
    protected abstract void Apply(TState state, IJournalEnvelope<TEvent> envelope);

    /// <inheritdoc />
    protected sealed override void TransitionState(TState state, IJournalEnvelope<TEvent> @event)
    {
        ArgumentNullException.ThrowIfNull(@event);
        Apply(state, @event);
    }

    private static InvalidOperationException NotRegistered(string call) =>
        new($"The event journal isn't registered on the silo: call {call}.");

    private async Task ExecuteCoreAsync(Task execution)
    {
        try
        {
            await execution;
        }
        catch (AggregateConflictException exception)
        {
            Journal.ReportConflictsExhausted(exception.Attempts);
            throw;
        }

        // Once the raise is confirmed: a command's snapshot is awaited, so its work ends with the call.
        if (_stateLoaded
            && _snapshots is { } snapshots
            && Journal.Snapshots is { } settings
            && snapshots.IsDue(Version, settings.Every))
        {
            await WriteSnapshotAsync(snapshots, SnapshotWriteReason.Command);
        }
    }

    // The confirmed state at the confirmed version, Orleans' State and Version, never TentativeState: in a reentrant
    // grain, it can hold another call's events that aren't stored yet.
    private async Task WriteSnapshotAsync(SnapshotTracker snapshots, SnapshotWriteReason reason)
    {
        var version = Version;
        if (await Journal.WriteSnapshotAsync(GetSnapshotStore(), State, version, reason, CancellationToken.None))
        {
            snapshots.Written(version);
        }
    }

    private Task CheckActivation(CancellationToken cancellationToken)
    {
        // Snapshots of another state than TState never get this far: the catalog's checks stop the silo at startup.
        _ = Key;
        return Task.CompletedTask;
    }

    // The metadata is created, and each event written and checked as it's stored, before Orleans takes the events.
    private IReadOnlyList<IJournalEnvelope<TEvent>> Record(
        TEvent[] events,
        TimeProvider timeProvider,
        IJournalEventIdGenerator ids)
    {
        var envelopes = Journal.Envelop(events, timeProvider, ids, RequestContext.Get);
        foreach (var envelope in envelopes)
        {
            Journal.Prepare(envelope);
        }

        return envelopes;
    }

    private AggregateJournal<TState, TEvent> CreateJournal()
    {
        var catalog = ServiceProvider.GetService<JournalAggregateCatalog>()
            ?? throw NotRegistered($"AddJournalAggregate<{GetType().Name}>");
        var registry = catalog.GetRegistry(GetType());
        var options = ServiceProvider.GetRequiredService<IOptions<EventJournalOptions>>().Value;
        var telemetry = ServiceProvider.GetService<JournalTelemetry>() ?? throw NotRegistered("AddEventJournal");
        return new AggregateJournal<TState, TEvent>(
            Key.ToStream(registry.AggregateType),
            registry,
            options.Source,
            telemetry,
            catalog.GetSnapshots(GetType()));
    }

    private IJournalStore GetStore() =>
        ServiceProvider.GetService<IJournalStore>()
        ?? throw new InvalidOperationException(
            $"No {nameof(IJournalStore)} is registered on the silo, which the CustomStorage log-consistency provider "
            + "needs: register one, such as with AddCairnPostgreSqlJournal().");

    private JournalSnapshotWriter GetSnapshotWriter() =>
        ServiceProvider.GetService<JournalSnapshotWriter>() ?? throw NotRegistered("AddEventJournal");

    // Never missing once the silo started: the startup validation stops a silo whose aggregate takes snapshots
    // without a snapshot store. There's no fallback to reading without it.
    private IJournalSnapshotStore GetSnapshotStore() =>
        ServiceProvider.GetService<IJournalSnapshotStore>()
        ?? throw new InvalidOperationException(
            $"The aggregate type '{Journal.Stream.AggregateType}' takes snapshots, but no {nameof(IJournalSnapshotStore)} "
            + "is registered on the silo: register one, such as with AddCairnPostgreSqlJournal().");
}
