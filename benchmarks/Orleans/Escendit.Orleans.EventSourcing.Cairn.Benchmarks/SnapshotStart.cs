// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Benchmarks;

/// <summary>
/// Where an activation of <see cref="SnapshotActivationBenchmarks"/> starts reading.
/// </summary>
public enum SnapshotStart
{
    /// <summary>
    /// The aggregate takes no snapshots: every event is read, as in version 1.
    /// </summary>
    Journal,

    /// <summary>
    /// A snapshot at the stream's last version: no event is read after it.
    /// </summary>
    Snapshot,

    /// <summary>
    /// A snapshot 999 events back, the most the default <c>every</c> of 1,000 leaves an activation to read after it.
    /// </summary>
    Behind,
}
