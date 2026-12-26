// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Relay.Strategies;

/// <summary>
/// How a database hands over its committed events in order: reading, acknowledging, and claiming a part of the
/// journal, with its own startup checks (see ADR 0007). A provider package, such as
/// <c>Escendit.Orleans.EventSourcing.Cairn.Relay.PostgreSQL</c>, brings one.
/// </summary>
/// <remarks>
/// <para>Every strategy:</para>
/// <list type="bullet">
///   <item><description>yields only committed events, and never one behind a position it has acknowledged;</description></item>
///   <item><description>keeps each stream in version order;</description></item>
///   <item><description>moves only forward when it acknowledges;</description></item>
///   <item><description>lets at most one instance hold a partition, apart from a short overlap when a connection is lost;</description></item>
///   <item><description>builds each <see cref="RelayedEvent"/> from the stored row, as stored;</description></item>
///   <item><description>sets <see cref="RelayBatch.HasMore"/> only when it knows more committed events follow the batch.</description></item>
/// </list>
/// </remarks>
public interface IJournalRelayStrategy
{
    /// <summary>
    /// Gets what the strategy guarantees about the order it relays events in, beyond each stream's version order.
    /// </summary>
    /// <value>The ordering.</value>
    RelayOrdering Ordering { get; }

    /// <summary>
    /// Lists the parts of the journal that relay independently, such as aggregate types. The relay calls it again
    /// from time to time, so a new part is found.
    /// </summary>
    /// <param name="relay">The relay's name.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The partitions.</returns>
    Task<IReadOnlyList<RelayPartition>> GetPartitionsAsync(string relay, CancellationToken cancellationToken);

    /// <summary>
    /// Tries to claim a partition for this relay instance.
    /// </summary>
    /// <param name="relay">The relay's name.</param>
    /// <param name="partition">The partition.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The claim, or <see langword="null"/> when another instance holds the partition.</returns>
    Task<IRelayClaim?> TryClaimAsync(string relay, RelayPartition partition, CancellationToken cancellationToken);

    /// <summary>
    /// Checks what the relay needs: the tables it reads, the columns, the rights, and the schema version. The relay
    /// publishes nothing while an <see cref="RelayFindingSeverity.Error"/> is found.
    /// </summary>
    /// <param name="relay">The relay's name.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The findings; none when everything is in place.</returns>
    Task<IReadOnlyList<RelayValidationFinding>> ValidateAsync(string relay, CancellationToken cancellationToken);
}
