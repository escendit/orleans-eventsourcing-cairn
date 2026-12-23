// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Tests.Snapshots;

using Escendit.Orleans.EventSourcing.Cairn.Journal;
using Escendit.Orleans.EventSourcing.Cairn.Snapshots;
using Xunit;

/// <summary>
/// Tests <see cref="SnapshotTracker"/>: when an activation is due a snapshot, counting from the snapshot it last read
/// or wrote, and from a background write still running.
/// </summary>
public class SnapshotTrackerTests
{
    /// <summary>
    /// A snapshot is due once the confirmed version is at least <c>every</c> events past the last snapshot, 0 without
    /// one.
    /// </summary>
    /// <param name="snapshotVersion">The version of the last snapshot.</param>
    /// <param name="confirmedVersion">The confirmed version.</param>
    /// <param name="due">Whether a snapshot is due.</param>
    [Theory]
    [InlineData(0, 0, false)]
    [InlineData(0, 2, false)]
    [InlineData(0, 3, true)]
    [InlineData(0, 4, true)]
    [InlineData(10, 12, false)]
    [InlineData(10, 13, true)]
    public void GivenTheLastSnapshotWhenAskingIfDueThenDueFromEveryEventsPastIt(
        int snapshotVersion,
        int confirmedVersion,
        bool due)
    {
        var tracker = new SnapshotTracker();
        tracker.Read(snapshotVersion);

        Assert.Equal(due, tracker.IsDue(confirmedVersion, every: 3));
    }

    /// <summary>
    /// A written snapshot counts as the last one; an older write never moves it back.
    /// </summary>
    [Fact]
    public void GivenAWrittenSnapshotWhenAskingIfDueThenCountsFromIt()
    {
        var tracker = new SnapshotTracker();
        tracker.Written(6);
        tracker.Written(3);

        Assert.Equal((false, true), (tracker.IsDue(8, every: 3), tracker.IsDue(9, every: 3)));
    }

    /// <summary>
    /// While a background write runs, it counts as the last snapshot, so the same snapshot isn't written twice.
    /// </summary>
    [Fact]
    public void GivenABackgroundWriteRunningWhenAskingIfDueThenCountsFromIt()
    {
        var tracker = new SnapshotTracker();
        tracker.Pending(Queued(6));

        Assert.Equal((false, true), (tracker.IsDue(8, every: 3), tracker.IsDue(9, every: 3)));
    }

    /// <summary>
    /// A background write that ran counts as the last snapshot after it's done.
    /// </summary>
    [Fact]
    public void GivenABackgroundWriteThatRanWhenAskingIfDueThenCountsFromIt()
    {
        var tracker = new SnapshotTracker();
        var write = Queued(6);
        write.Complete(written: true);
        tracker.Pending(write);

        Assert.Equal((false, 6), (tracker.IsDue(8, every: 3), tracker.Version));
    }

    /// <summary>
    /// A background write that was dropped or failed doesn't count: the next chance writes at once.
    /// </summary>
    [Fact]
    public void GivenABackgroundWriteThatDidntRunWhenAskingIfDueThenCountsFromTheSnapshotBefore()
    {
        var tracker = new SnapshotTracker();
        tracker.Read(2);
        var write = Queued(6);
        write.Complete(written: false);
        tracker.Pending(write);

        Assert.Equal((true, 2), (tracker.IsDue(6, every: 3), tracker.Version));
    }

    /// <summary>
    /// A snapshot may be taken on request when the confirmed version is past the last snapshot, whatever <c>every</c>.
    /// </summary>
    [Fact]
    public void GivenTheLastSnapshotWhenAskingIfAheadThenAheadOnlyPastIt()
    {
        var tracker = new SnapshotTracker();
        tracker.Read(4);

        Assert.Equal((false, true), (tracker.IsAhead(4), tracker.IsAhead(5)));
    }

    private static QueuedSnapshot Queued(int version) =>
        new(null!, new JournalStreamId("sales.order", "org-01", "order-01"), new JournalSnapshot(version, 1, "hash", "{}"u8.ToArray()));
}
