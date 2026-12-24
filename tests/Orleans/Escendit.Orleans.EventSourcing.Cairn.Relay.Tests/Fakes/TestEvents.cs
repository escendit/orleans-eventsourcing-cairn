// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Relay.Tests.Fakes;

/// <summary>
/// Relayed events with fixed, neutral values.
/// </summary>
public static class TestEvents
{
    /// <summary>
    /// Returns an event of <c>sales.order</c>, or another aggregate type, numbered so a test can tell them apart.
    /// </summary>
    /// <param name="number">The event's number, also its id and its version.</param>
    /// <param name="aggregateType">The aggregate type.</param>
    /// <returns>The event.</returns>
    public static RelayedEvent Create(int number, string aggregateType = "sales.order") =>
        new()
        {
            Id = new Guid(number, 0, 0, new byte[8]),
            Source = "/sales/order",
            Type = "com.example.sales.order.placed.v1",
            Subject = "order-01",
            Time = new DateTimeOffset(2027, 1, 15, 9, 30, 0, TimeSpan.Zero),
            DataContentType = "application/json",
            DataSchema = "urn:com.example:sales.order.placed:1.0",
            Data = "{\"total\":10}"u8.ToArray(),
            AuthType = "service",
            AuthId = "sales",
            RaisedAt = new DateTimeOffset(2027, 1, 15, 9, 30, 0, TimeSpan.Zero),
            RecordedAt = new DateTimeOffset(2027, 1, 15, 9, 30, 1, TimeSpan.Zero),
            Organization = "org-01",
            AggregateType = aggregateType,
            AggregateVersion = number,
        };

    /// <summary>
    /// Describes events for the log: their versions, in order.
    /// </summary>
    /// <param name="events">The events.</param>
    /// <returns>The versions, such as <c>1,2</c>.</returns>
    public static string Describe(IEnumerable<RelayedEvent> events) =>
        string.Join(',', events.Select(relayedEvent => relayedEvent.AggregateVersion));
}
