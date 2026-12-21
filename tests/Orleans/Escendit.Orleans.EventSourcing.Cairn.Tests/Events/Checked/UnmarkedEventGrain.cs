// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Tests.Events.Checked;

using global::Orleans.EventSourcing;

/// <summary>
/// A journaled grain whose event base type doesn't implement <see cref="IJournalEvent"/>.
/// </summary>
[Aggregate("catalog.unmarked")]
public sealed class UnmarkedEventGrain : JournaledGrain<WidgetState, UnmarkedEvent>;
