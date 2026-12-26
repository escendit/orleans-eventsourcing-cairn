// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Relay.PostgreSQL;

using Escendit.Orleans.EventSourcing.Cairn.Relay.Strategies;

/// <summary>
/// Options for one relay's transaction horizon, named by the relay: set with
/// <c>postgres.UseTransactionHorizon(options => ...)</c>.
/// </summary>
public sealed class TransactionHorizonOptions
{
    /// <summary>
    /// Gets or sets the aggregate types the relay reads. Empty reads every aggregate type in the catalog, and a new
    /// one when it's catalogued; a relay whose role is granted only some aggregate types
    /// (<c>Create.RelayAccess(role, aggregateTypes)</c>) lists them here.
    /// </summary>
    /// <value>The aggregate types, such as <c>sales.order</c>. The default is empty: every catalogued type.</value>
    public IReadOnlyList<string> AggregateTypes { get; set; } = [];

    /// <summary>
    /// Gets or sets the most events one batch holds. Each read fetches one row more, to tell whether more events follow
    /// the batch (<c>RelayBatch.HasMore</c>), and reads that row again with the next batch.
    /// </summary>
    /// <value>From 1 to 10,000. The default is 100.</value>
    public int BatchSize { get; set; } = 100;

    /// <summary>
    /// Gets or sets how long a claim waits after a read that found nothing. Each empty read doubles it, up to
    /// <see cref="PollMaxDelay"/>, and a read that finds events resets it.
    /// </summary>
    /// <value>More than zero. The default is 100 milliseconds.</value>
    public TimeSpan PollMinDelay { get; set; } = TimeSpan.FromMilliseconds(100);

    /// <summary>
    /// Gets or sets the longest a claim waits between two reads.
    /// </summary>
    /// <value>At least <see cref="PollMinDelay"/>. The default is 5 seconds.</value>
    public TimeSpan PollMaxDelay { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Gets or sets how often a claim checks that its connection still holds its lock, so a lost claim stops
    /// publishing within that time, even while a publish is being retried.
    /// </summary>
    /// <value>More than zero. The default is 10 seconds.</value>
    public TimeSpan LockCheckInterval { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Gets or sets what the startup checks do when the relay's role has more rights than the relay needs: anything
    /// beyond <c>SELECT</c> on the journal tables and the catalog, <c>DELETE</c> or <c>TRUNCATE</c> on
    /// <c>relays.checkpoints</c>, owning one of them, or superuser.
    /// </summary>
    /// <value>The check. The default is <see cref="RelayPrivilegeCheck.Warn"/>.</value>
    public RelayPrivilegeCheck PrivilegeCheck { get; set; } = RelayPrivilegeCheck.Warn;
}
