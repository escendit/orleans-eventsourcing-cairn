// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Events;

/// <summary>
/// An event as it's stored: its CloudEvent <c>type</c> and <c>dataschema</c>, and its <c>data</c>.
/// </summary>
/// <param name="Type">The CloudEvent <c>type</c>, such as <c>com.example.sales.order.placed.v2</c>.</param>
/// <param name="DataSchema">The CloudEvent <c>dataschema</c>.</param>
/// <param name="Data">The event as UTF-8 JSON, from its source-generated metadata.</param>
internal sealed record SerializedEvent(string Type, string DataSchema, ReadOnlyMemory<byte> Data);
