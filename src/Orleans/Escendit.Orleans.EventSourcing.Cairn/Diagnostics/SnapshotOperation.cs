// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Diagnostics;

using System.Diagnostics;

/// <summary>
/// A snapshot read or write in progress, as <see cref="JournalTelemetry"/> started it.
/// </summary>
/// <param name="Activity">Its span, or <see langword="null"/> when nothing listens.</param>
/// <param name="StartedAt">Its start, as a timestamp of the telemetry's clock.</param>
/// <param name="AggregateType">The aggregate type.</param>
/// <param name="Reason">Why the snapshot is written, or <see langword="null"/> for a read.</param>
internal readonly record struct SnapshotOperation(
    Activity? Activity,
    long StartedAt,
    string AggregateType,
    SnapshotWriteReason? Reason);
