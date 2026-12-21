// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Tests.Events.Checked;

/// <summary>
/// A gadget was created: major 1. It derives from <see cref="GadgetEvent"/>, which an old major must not, since it's
/// never raised, only read and upcast.
/// </summary>
/// <param name="Name">The gadget's name.</param>
public sealed record GadgetCreatedV1(string Name) : GadgetEvent;
