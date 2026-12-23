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
    /// Where a read started from: <see cref="Snapshot"/> or <see cref="Journal"/>.
    /// </summary>
    public const string ReadSource = "cairn.read.source";

    /// <summary>
    /// How a snapshot read ended: <see cref="Used"/>, or why the snapshot was ignored.
    /// </summary>
    public const string SnapshotReadOutcome = "cairn.snapshot.read.outcome";

    /// <summary>
    /// How a snapshot write ended: <see cref="Written"/>, <see cref="Failed"/>, or <see cref="Dropped"/>.
    /// </summary>
    public const string SnapshotWriteOutcome = "cairn.snapshot.write.outcome";

    /// <summary>
    /// Why a snapshot was written: <see cref="Command"/>, <see cref="Request"/>, or <see cref="Read"/>.
    /// </summary>
    public const string SnapshotReason = "cairn.snapshot.reason";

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

    /// <summary>
    /// The read source when the read started from a snapshot, and read only the events after it.
    /// </summary>
    public const string Snapshot = "snapshot";

    /// <summary>
    /// The read source when the read started from the stream's first event.
    /// </summary>
    public const string Journal = "journal";

    /// <summary>
    /// The snapshot read outcome of <see cref="Diagnostics.SnapshotReadOutcome.Used"/>.
    /// </summary>
    public const string Used = "used";

    /// <summary>
    /// The snapshot read outcome of <see cref="Diagnostics.SnapshotReadOutcome.Missing"/>.
    /// </summary>
    public const string Missing = "missing";

    /// <summary>
    /// The snapshot read outcome of <see cref="Diagnostics.SnapshotReadOutcome.StateMismatch"/>.
    /// </summary>
    public const string StateMismatch = "state_mismatch";

    /// <summary>
    /// The snapshot read outcome of <see cref="Diagnostics.SnapshotReadOutcome.EventMismatch"/>.
    /// </summary>
    public const string EventMismatch = "event_mismatch";

    /// <summary>
    /// The snapshot read outcome of <see cref="Diagnostics.SnapshotReadOutcome.Unreadable"/>.
    /// </summary>
    public const string Unreadable = "unreadable";

    /// <summary>
    /// The snapshot read outcome of <see cref="Diagnostics.SnapshotReadOutcome.Cancelled"/>.
    /// </summary>
    public const string Cancelled = "cancelled";

    /// <summary>
    /// The snapshot read or write outcome when the store, or the state's serialization, failed.
    /// </summary>
    public const string Failed = "failed";

    /// <summary>
    /// The snapshot write outcome when the store answered: it wrote the snapshot, had it or a later one already, or
    /// has no event at its version.
    /// </summary>
    public const string Written = "written";

    /// <summary>
    /// The snapshot write outcome when a background write was dropped: the queue was full, or the silo stopped.
    /// </summary>
    public const string Dropped = "dropped";

    /// <summary>
    /// The snapshot reason of <see cref="SnapshotWriteReason.Command"/>.
    /// </summary>
    public const string Command = "command";

    /// <summary>
    /// The snapshot reason of <see cref="SnapshotWriteReason.Request"/>.
    /// </summary>
    public const string Request = "request";

    /// <summary>
    /// The snapshot reason of <see cref="SnapshotWriteReason.Read"/>.
    /// </summary>
    public const string Read = "read";
}
