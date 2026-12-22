// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Diagnostics;

using System.Diagnostics;

/// <summary>
/// An append or a read in progress, as <see cref="JournalTelemetry"/> started it.
/// </summary>
/// <param name="Activity">Its span, or <see langword="null"/> when nothing listens.</param>
/// <param name="StartedAt">Its start, as a timestamp of the telemetry's clock.</param>
/// <param name="AggregateType">The aggregate type.</param>
/// <param name="ReadReason">Why the state is read, or <see langword="null"/> for an append.</param>
internal readonly record struct JournalOperation(
    Activity? Activity,
    long StartedAt,
    string AggregateType,
    string? ReadReason);
