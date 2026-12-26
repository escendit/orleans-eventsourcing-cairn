// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Relay;

using Escendit.Orleans.EventSourcing.Cairn.Relay.Strategies;

/// <summary>
/// Options for one relay, named by the relay: set with <c>relay.Configure(options => ...)</c> in
/// <see cref="JournalRelayServiceCollectionExtensions.AddCairnRelay"/>.
/// </summary>
public sealed class JournalRelayOptions
{
    /// <summary>
    /// Gets or sets the weakest ordering the relay accepts from its strategy. A strategy that declares less stops the
    /// relay when it starts, instead of quietly relaying in a weaker order.
    /// </summary>
    /// <value>The ordering, or <see langword="null"/> to accept any. The default is <see langword="null"/>.</value>
    public RelayOrdering? RequiredOrdering { get; set; }

    /// <summary>
    /// Gets or sets how long the relay waits before it publishes a batch again, after the first failure. Each failure
    /// doubles it, up to <see cref="PublishRetryMaxDelay"/>.
    /// </summary>
    /// <value>More than zero. The default is 1 second.</value>
    public TimeSpan PublishRetryInitialDelay { get; set; } = TimeSpan.FromSeconds(1);

    /// <summary>
    /// Gets or sets the longest the relay waits between two tries of a batch.
    /// </summary>
    /// <value>At least <see cref="PublishRetryInitialDelay"/>. The default is 1 minute.</value>
    public TimeSpan PublishRetryMaxDelay { get; set; } = TimeSpan.FromMinutes(1);

    /// <summary>
    /// Gets or sets how often the relay lists its strategy's partitions, and tries to claim those it doesn't hold:
    /// new aggregate types, partitions another instance let go, and its own lost claims.
    /// </summary>
    /// <value>More than zero. The default is 10 seconds.</value>
    public TimeSpan ClaimInterval { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Gets or sets how long the relay waits before it runs its strategy's startup checks again, after they found an
    /// error.
    /// </summary>
    /// <value>More than zero. The default is 30 seconds.</value>
    public TimeSpan ValidationRetryInterval { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Gets or sets how far behind the relay may be before its health check reports it as degraded: in a partition it
    /// holds, the time since the oldest event it read and hasn't acknowledged was recorded, or, between two batches
    /// while more follow, since the newest event it acknowledged was. Once the partition catches up, it isn't behind.
    /// </summary>
    /// <value>
    /// More than zero, or <see langword="null"/> not to report the lag. The default is 5 minutes.
    /// </value>
    public TimeSpan? LagThreshold { get; set; } = TimeSpan.FromMinutes(5);
}
