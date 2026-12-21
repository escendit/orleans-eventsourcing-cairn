// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Tests.Events.Checked;

using global::Orleans.EventSourcing;

/// <summary>
/// A journaled grain without an event base type: <c>JournaledGrain&lt;TState&gt;</c> raises <see cref="object"/>.
/// </summary>
[Aggregate("catalog.untyped")]
public sealed class ObjectEventGrain : JournaledGrain<WidgetState>;
