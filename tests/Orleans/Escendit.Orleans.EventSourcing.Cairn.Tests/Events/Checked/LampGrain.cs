// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Tests.Events.Checked;

using global::Orleans.EventSourcing;

/// <summary>
/// The <c>catalog.lamp</c> aggregate: one event with three majors, chained by two upcasters.
/// </summary>
[Aggregate("catalog.lamp")]
public sealed class LampGrain : JournaledGrain<WidgetState, LampEvent>;
