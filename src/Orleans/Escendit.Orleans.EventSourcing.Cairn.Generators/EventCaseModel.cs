// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Generators;

/// <summary>
/// One case of the generated dispatch: an event type, and the state's <c>Apply</c> it goes to.
/// </summary>
/// <param name="EventType">The event's type, fully qualified.</param>
/// <param name="TargetType">The type the chosen <c>Apply</c> takes, or the type of its envelope, fully qualified.</param>
/// <param name="Envelope">Whether the chosen <c>Apply</c> takes the envelope.</param>
internal sealed record EventCaseModel(string EventType, string TargetType, bool Envelope);
