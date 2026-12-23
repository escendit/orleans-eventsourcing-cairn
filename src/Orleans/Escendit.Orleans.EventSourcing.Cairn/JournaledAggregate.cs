// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn;

using Escendit.Orleans.EventSourcing.Cairn.Aggregates;
using Escendit.Orleans.EventSourcing.Cairn.Diagnostics;
using Escendit.Orleans.EventSourcing.Cairn.Events;
using Escendit.Orleans.EventSourcing.Cairn.Journal;
using global::Orleans;
using global::Orleans.EventSourcing;
using global::Orleans.EventSourcing.CustomStorage;
using global::Orleans.Runtime;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

/// <summary>
/// The base class of a journaled grain whose events are stored in the journal: an aggregate. It runs commands with
/// conditional raises, creates each event's metadata, and implements <c>ICustomStorageInterface</c> for the
/// <c>CustomStorage</c> log-consistency provider.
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
/// </remarks>
/// <example>
/// <code>
/// [Aggregate("sales.order")]
/// [LogConsistencyProvider(ProviderName = "Journal")]
/// public sealed class OrderGrain : JournaledAggregate&lt;OrderState, OrderEvent&gt;, IOrderGrain
/// {
///     public Task Place(PlaceOrder command) =>
///         Execute(state => state.Placed ? throw new OrderAlreadyPlacedException() : [new OrderPlaced(command.Lines)]);
///
///     protected override void Apply(OrderState state, OrderEvent @event) => state.Apply(@event);
/// }
/// </code>
/// </example>
/// <typeparam name="TState">The aggregate's state.</typeparam>
/// <typeparam name="TEvent">The aggregate's event base type, which every event of the aggregate derives from.</typeparam>
public abstract class JournaledAggregate<TState, TEvent>
    : JournaledGrain<TState, Recorded<TEvent>>, ICustomStorageInterface<TState, Recorded<TEvent>>
    where TState : class, new()
    where TEvent : class, IJournalEvent
{
    private AggregateKey? _key;
    private AggregateJournal<TState, TEvent>? _journal;
    private bool _stateLoaded;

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
        // so an invalid key, or snapshots of another state, must fail the activation first.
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
        return new KeyValuePair<int, TState>(read.Version, read.State);
    }

    /// <summary>
    /// Appends raised events to the journal, after the aggregate's version.
    /// </summary>
    /// <remarks>
    /// Called by the <c>CustomStorage</c> log-consistency provider; grain code never calls it, but raises events with
    /// <see cref="Execute"/>.
    /// </remarks>
    /// <param name="updates">The events with their metadata.</param>
    /// <param name="expectedVersion">The aggregate's version before them.</param>
    /// <returns><see langword="false"/> if another writer appended first; nothing was stored then.</returns>
    public Task<bool> ApplyUpdatesToStorage(IReadOnlyList<Recorded<TEvent>> updates, int expectedVersion) =>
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
    /// correlation, causation, and trace context from the call's <c>RequestContext</c> (see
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
        return ReportConflictsExhaustedAsync(ConditionalExecution.RunAsync<TState, TEvent, Recorded<TEvent>>(
            () => State,
            decide,
            events => Record(events, timeProvider, ids),
            recorded => RaiseConditionalEvents(recorded),
            RefreshNow,
            options.MaxExecuteAttempts));
    }

    /// <summary>
    /// Folds an event into the state.
    /// </summary>
    /// <remarks>
    /// Pure and total: it changes only the state, and never throws for an event that was raised. It runs when an event
    /// is stored and when the aggregate is read back, with every stored event upcast to its current shape.
    /// </remarks>
    /// <param name="state">The state.</param>
    /// <param name="domainEvent">The event.</param>
    protected abstract void Apply(TState state, TEvent domainEvent);

    /// <inheritdoc />
    protected sealed override void TransitionState(TState state, Recorded<TEvent> @event)
    {
        ArgumentNullException.ThrowIfNull(@event);
        Apply(state, @event.Event);
    }

    private static InvalidOperationException NotRegistered(string call) =>
        new($"The event journal isn't registered on the silo: call {call}.");

    private async Task ReportConflictsExhaustedAsync(Task execution)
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
    }

    private Task CheckActivation(CancellationToken cancellationToken)
    {
        _ = Key;
        var snapshots = ServiceProvider.GetService<JournalAggregateCatalog>()?.GetSnapshots(GetType());
        if (snapshots is not null && snapshots.StateType != typeof(TState))
        {
            throw new InvalidOperationException(
                $"The grain {GetType()} registers snapshots of {snapshots.StateType}, but its state is "
                + $"{typeof(TState)}: pass the JsonTypeInfo of {typeof(TState).Name} to WithSnapshots.");
        }

        return Task.CompletedTask;
    }

    // The metadata is created, and each event written and checked as it's stored, before Orleans takes the events.
    private IReadOnlyList<Recorded<TEvent>> Record(TEvent[] events, TimeProvider timeProvider, IJournalEventIdGenerator ids)
    {
        var recorded = RecordedFactory.Create(events, Organization, timeProvider, ids, RequestContext.Get);
        foreach (var @event in recorded)
        {
            Journal.Prepare(@event);
        }

        return recorded;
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

    // Never missing once the silo started: the startup validation stops a silo whose aggregate takes snapshots
    // without a snapshot store. There's no fallback to reading without it.
    private IJournalSnapshotStore GetSnapshotStore() =>
        ServiceProvider.GetService<IJournalSnapshotStore>()
        ?? throw new InvalidOperationException(
            $"The aggregate type '{Journal.Stream.AggregateType}' takes snapshots, but no {nameof(IJournalSnapshotStore)} "
            + "is registered on the silo: register one, such as with AddCairnPostgreSqlJournal().");
}
