// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Snapshots;

/// <summary>
/// Tracks an activation's last snapshot, the one it read or wrote, and the background write it queued, to tell when
/// it's due another.
/// </summary>
/// <remarks>
/// One per activation, used on the grain's scheduler only. A background write is never waited for: only whether it's
/// done is read, so the grain's scheduler never waits for the database.
/// </remarks>
internal sealed class SnapshotTracker
{
    private int _version;
    private QueuedSnapshot? _pending;

    /// <summary>
    /// Gets the version of the last snapshot that's known to be stored, or 0.
    /// </summary>
    /// <value>The version.</value>
    public int Version
    {
        get
        {
            Settle();
            return _version;
        }
    }

    /// <summary>
    /// Records the snapshot a read started from.
    /// </summary>
    /// <param name="version">Its version, or 0 when the read started from none.</param>
    public void Read(int version) => _version = version;

    /// <summary>
    /// Records a snapshot that was written, or that the store already had.
    /// </summary>
    /// <param name="version">Its version.</param>
    public void Written(int version) => _version = Math.Max(_version, version);

    /// <summary>
    /// Records a background write that was queued.
    /// </summary>
    /// <param name="write">The write.</param>
    public void Pending(QueuedSnapshot write) => _pending = write;

    /// <summary>
    /// Tells whether the activation is due a snapshot: at least <paramref name="every"/> events past its last one,
    /// counting a background write that's still running as written.
    /// </summary>
    /// <param name="confirmedVersion">The confirmed version.</param>
    /// <param name="every">How many events between snapshots.</param>
    /// <returns><see langword="true"/> if a snapshot is due.</returns>
    public bool IsDue(int confirmedVersion, int every) => confirmedVersion - Counted() >= every;

    /// <summary>
    /// Tells whether the confirmed version is past the last snapshot, counting a background write that's still
    /// running as written.
    /// </summary>
    /// <param name="confirmedVersion">The confirmed version.</param>
    /// <returns><see langword="true"/> if a snapshot would be at a later version.</returns>
    public bool IsAhead(int confirmedVersion) => confirmedVersion > Counted();

    private int Counted()
    {
        Settle();
        return _pending is { } pending ? Math.Max(_version, pending.Snapshot.Version) : _version;
    }

    // A background write that's done either counts as written or, dropped or failed, is forgotten.
    private void Settle()
    {
        if (_pending is not { IsDone: true } pending)
        {
            return;
        }

        if (pending.IsWritten)
        {
            Written(pending.Snapshot.Version);
        }

        _pending = null;
    }
}
