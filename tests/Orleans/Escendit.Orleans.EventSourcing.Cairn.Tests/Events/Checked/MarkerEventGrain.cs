// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Tests.Events.Checked;

using global::Orleans.EventSourcing;

/// <summary>
/// A journaled grain whose event base type is <see cref="IJournalEvent"/> itself, not a type of its own.
/// </summary>
[Aggregate("catalog.marker")]
public sealed class MarkerEventGrain : JournaledGrain<WidgetState, IJournalEvent>;
