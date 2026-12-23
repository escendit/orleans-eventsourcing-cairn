// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Aggregates;

using System.Diagnostics;

/// <summary>
/// An aggregate's state as read: its version, the state, and the version of the snapshot it was read from.
/// </summary>
/// <typeparam name="TState">The aggregate's state.</typeparam>
/// <param name="Version">The aggregate's version.</param>
/// <param name="State">The state at that version.</param>
/// <param name="SnapshotVersion">The version of the snapshot the read started from, or 0 when it read every event.</param>
/// <param name="Trace">The read's span, or the default when nothing listened: a background snapshot links to it.</param>
internal readonly record struct AggregateRead<TState>(
    int Version,
    TState State,
    int SnapshotVersion,
    ActivityContext Trace = default);
