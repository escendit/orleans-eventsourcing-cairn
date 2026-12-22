// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Diagnostics;

/// <summary>
/// The names and values of the attributes on the journal's spans and metrics. None of them names an organization or
/// an aggregate, so each has few values.
/// </summary>
internal static class JournalTelemetryTags
{
    /// <summary>
    /// The aggregate type, such as <c>sales.order</c>.
    /// </summary>
    public const string AggregateType = "cairn.aggregate.type";

    /// <summary>
    /// The number of events appended or read.
    /// </summary>
    public const string EventCount = "cairn.event.count";

    /// <summary>
    /// How an append ended: <see cref="Appended"/> or <see cref="Conflict"/>.
    /// </summary>
    public const string AppendOutcome = "cairn.append.outcome";

    /// <summary>
    /// Why the state was read: <see cref="Activation"/> or <see cref="Reload"/>.
    /// </summary>
    public const string ReadReason = "cairn.read.reason";

    /// <summary>
    /// The full name of the type of the exception an operation failed with, as OpenTelemetry names it.
    /// </summary>
    public const string ErrorType = "error.type";

    /// <summary>
    /// The append outcome when every event was appended.
    /// </summary>
    public const string Appended = "appended";

    /// <summary>
    /// The append outcome when another writer appended first, and nothing was appended.
    /// </summary>
    public const string Conflict = "conflict";

    /// <summary>
    /// The read reason of <see cref="JournalReadReason.Activation"/>.
    /// </summary>
    public const string Activation = "activation";

    /// <summary>
    /// The read reason of <see cref="JournalReadReason.Reload"/>.
    /// </summary>
    public const string Reload = "reload";
}
