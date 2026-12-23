// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Events;

using Escendit.Orleans.EventSourcing.Cairn.Snapshots;
using Escendit.Orleans.EventSourcing.Cairn.Upcasting;

/// <summary>
/// What one grain's <c>AddJournalAggregate</c> configured, as given: checked at startup, then built into its
/// <see cref="EventRegistry"/>.
/// </summary>
/// <param name="GrainType">The grain's CLR type.</param>
/// <param name="Events">The current shapes of its events, in the order they were registered.</param>
/// <param name="Upcasters">Its upcasters, in the order they were registered.</param>
/// <param name="Snapshots">Its snapshots, or <see langword="null"/> when it takes none.</param>
internal sealed record JournalAggregateRegistration(
    Type GrainType,
    IReadOnlyList<EventRegistration> Events,
    IReadOnlyList<UpcasterRegistration> Upcasters,
    SnapshotRegistration? Snapshots = null);
