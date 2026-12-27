// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Events;

using Escendit.Orleans.EventSourcing.Cairn.Aggregates;

/// <summary>
/// The current shape of one event of an aggregate: how it's stored, and how it's written and read.
/// </summary>
/// <param name="ClrType">The event's CLR type.</param>
/// <param name="TypeName">
/// The CloudEvent <c>type</c> it's stored as, parsed when it was registered: <c>com.example.sales.order.placed.v2</c>.
/// </param>
/// <param name="DataSchema">The CloudEvent <c>dataschema</c> it's stored with.</param>
/// <param name="Serialize">Writes an event of <paramref name="ClrType"/> as UTF-8 JSON, with its source-generated metadata.</param>
/// <param name="Deserialize">Reads UTF-8 JSON as an event of <paramref name="ClrType"/>, with the same metadata.</param>
/// <param name="Envelop">
/// Puts an event of <paramref name="ClrType"/> in a <see cref="JournalEnvelope{TEvent}"/> of that exact type, with its
/// metadata.
/// </param>
internal sealed record EventRegistration(
    Type ClrType,
    EventTypeName TypeName,
    string DataSchema,
    Func<object, byte[]> Serialize,
    Func<ReadOnlyMemory<byte>, object?> Deserialize,
    Func<EnvelopeMetadata, object, object> Envelop)
{
    /// <summary>
    /// Gets the CloudEvent <c>type</c> as stored.
    /// </summary>
    /// <value>The type, such as <c>com.example.sales.order.placed.v2</c>.</value>
    public string EventType { get; } = TypeName.ToString();
}
