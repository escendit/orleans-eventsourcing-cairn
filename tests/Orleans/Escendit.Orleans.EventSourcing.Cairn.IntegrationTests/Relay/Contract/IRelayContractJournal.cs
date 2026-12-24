// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Relay.Contract;

using Escendit.Orleans.EventSourcing.Cairn.Relay.Strategies;
using Escendit.Orleans.EventSourcing.Cairn.Testing.Fakes;

/// <summary>
/// What the strategy contract's tests need of a database: a journal with the aggregate types <c>sales.order</c> and
/// <c>sales.invoice</c> in <c>org-01</c>, appends that commit now or when the test says, and relay instances.
/// </summary>
public interface IRelayContractJournal : IAsyncDisposable
{
    /// <summary>
    /// Gets the clock the strategies wait on.
    /// </summary>
    /// <value>The clock.</value>
    ManualTimeProvider Time { get; }

    /// <summary>
    /// Gets how long a claim waits after a read that found nothing.
    /// </summary>
    /// <value>The delay; a timer of this length means the claim is waiting for events.</value>
    TimeSpan PollDelay { get; }

    /// <summary>
    /// Creates a strategy as one relay instance would.
    /// </summary>
    /// <param name="relay">The relay's name.</param>
    /// <returns>The strategy.</returns>
    IJournalRelayStrategy CreateStrategy(string relay);

    /// <summary>
    /// Appends one event, the way the silo does, and commits it.
    /// </summary>
    /// <param name="aggregateType">The aggregate type.</param>
    /// <param name="aggregateId">The aggregate id.</param>
    /// <param name="version">The event's version.</param>
    /// <param name="number">The event's number, which tells it apart.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that completes when it's committed.</returns>
    Task AppendAsync(string aggregateType, string aggregateId, int version, int number, CancellationToken cancellationToken);

    /// <summary>
    /// Appends one event of <c>sales.order</c>, the way the silo does, and leaves its transaction open.
    /// </summary>
    /// <param name="aggregateId">The aggregate id.</param>
    /// <param name="version">The event's version.</param>
    /// <param name="number">The event's number, which tells it apart.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The open append.</returns>
    Task<IPendingAppend> BeginAppendAsync(string aggregateId, int version, int number, CancellationToken cancellationToken);

    /// <summary>
    /// Returns the next version of a stream of <c>sales.order</c>: one more than its last committed event.
    /// </summary>
    /// <param name="aggregateId">The aggregate id.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The version.</returns>
    Task<int> NextVersionAsync(string aggregateId, CancellationToken cancellationToken);

    /// <summary>
    /// Returns the number <see cref="AppendAsync"/> gave an event, from its id.
    /// </summary>
    /// <param name="relayedEvent">The event.</param>
    /// <returns>The number.</returns>
    int NumberOf(Cairn.Relay.RelayedEvent relayedEvent);

    /// <summary>
    /// Loses every claim the relays hold, as a lost connection would.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that completes when the claims are lost on the database's side.</returns>
    Task LoseClaimsAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Makes a claim notice that it was lost, such as by letting its next check fall due.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that completes when the check has fallen due.</returns>
    Task LetClaimsNoticeAsync(CancellationToken cancellationToken);
}
