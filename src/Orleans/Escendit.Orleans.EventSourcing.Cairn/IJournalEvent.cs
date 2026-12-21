// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn;

using System.Diagnostics.CodeAnalysis;

/// <summary>
/// Marks an event that's stored in the journal: the <c>data</c> of a stored CloudEvent, not the envelope.
/// </summary>
/// <remarks>
/// <para>
/// A grain's event base type, the <c>TEvent</c> of its <see cref="JournaledAggregate{TState, TEvent}"/>, implements
/// it, and so does every current event, through that base type.
/// </para>
/// <para>
/// An older major, which is only read and upcast, implements it on its own and must not derive from the event base
/// type: it's never raised. Each major is a standalone type; only the upcasters chain them.
/// </para>
/// </remarks>
[SuppressMessage(
    "Design",
    "CA1040:Avoid empty interfaces",
    Justification = "A compile-time marker for the builder's generic constraints, as CA1040's documentation allows.")]
public interface IJournalEvent;
