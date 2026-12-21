// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Tests.Events.Checked;

using System.Text.Json.Serialization;

/// <summary>
/// The source-generated System.Text.Json metadata of the <c>catalog.gadget</c> events.
/// </summary>
[JsonSerializable(typeof(GadgetCreated))]
[JsonSerializable(typeof(GadgetCreatedV1))]
public sealed partial class GadgetJson : JsonSerializerContext;
