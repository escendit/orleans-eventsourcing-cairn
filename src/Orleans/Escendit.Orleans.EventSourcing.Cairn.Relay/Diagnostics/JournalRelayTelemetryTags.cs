// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Relay.Diagnostics;

/// <summary>
/// The names and values of the attributes on the relay's spans and metrics. None of them names an organization or
/// an aggregate, so each has few values.
/// </summary>
internal static class JournalRelayTelemetryTags
{
    /// <summary>
    /// The relay's name, such as <c>orders-to-streams</c>.
    /// </summary>
    public const string RelayName = "cairn.relay.name";

    /// <summary>
    /// The aggregate type, such as <c>sales.order</c>, as the journal's telemetry names it.
    /// </summary>
    public const string AggregateType = "cairn.aggregate.type";

    /// <summary>
    /// The number of events published.
    /// </summary>
    public const string EventCount = "cairn.event.count";

    /// <summary>
    /// How a publish ended: <see cref="Published"/> or <see cref="Failed"/>.
    /// </summary>
    public const string PublishOutcome = "cairn.relay.publish.outcome";

    /// <summary>
    /// The full name of the type of the exception a publish failed with, as OpenTelemetry names it.
    /// </summary>
    public const string ErrorType = "error.type";

    /// <summary>
    /// The publish outcome when the broker has every event.
    /// </summary>
    public const string Published = "published";

    /// <summary>
    /// The publish outcome when the publisher threw.
    /// </summary>
    public const string Failed = "failed";
}
