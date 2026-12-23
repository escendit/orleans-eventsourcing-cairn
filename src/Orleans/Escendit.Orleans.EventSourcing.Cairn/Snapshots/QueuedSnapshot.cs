// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Snapshots;

using System.Diagnostics;
using Escendit.Orleans.EventSourcing.Cairn.Journal;

/// <summary>
/// A snapshot write queued to run in the background, and what came of it.
/// </summary>
/// <remarks>
/// The writer completes it off the grain's scheduler; the grain only reads <see cref="IsDone"/> and
/// <see cref="IsWritten"/>, and never waits for it.
/// </remarks>
/// <param name="store">The snapshot store to write to.</param>
/// <param name="stream">The aggregate's stream.</param>
/// <param name="snapshot">The snapshot, its state already serialized.</param>
/// <param name="read">The span of the read that queued it, or the default when nothing listened.</param>
internal sealed class QueuedSnapshot(
    IJournalSnapshotStore store,
    JournalStreamId stream,
    JournalSnapshot snapshot,
    ActivityContext read = default)
{
    private const int Queued = 0;
    private const int Written = 1;
    private const int NotWritten = 2;

    private readonly TaskCompletionSource<bool> _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private volatile int _state;

    /// <summary>
    /// Gets the snapshot store to write to.
    /// </summary>
    /// <value>The store.</value>
    public IJournalSnapshotStore Store => store;

    /// <summary>
    /// Gets the aggregate's stream.
    /// </summary>
    /// <value>The stream.</value>
    public JournalStreamId Stream => stream;

    /// <summary>
    /// Gets the snapshot.
    /// </summary>
    /// <value>The snapshot.</value>
    public JournalSnapshot Snapshot => snapshot;

    /// <summary>
    /// Gets the span of the read that queued the write, which the write's span links to.
    /// </summary>
    /// <value>The read's span, or the default when nothing listened.</value>
    public ActivityContext Read => read;

    /// <summary>
    /// Gets a value indicating whether the write is done: it ran, was dropped, or failed.
    /// </summary>
    /// <value><see langword="true"/> once done.</value>
    public bool IsDone => _state != Queued;

    /// <summary>
    /// Gets a value indicating whether the store answered the write: the snapshot was written, the store already had
    /// it or a later one, or the event at its version is gone.
    /// </summary>
    /// <value><see langword="true"/> if the store answered.</value>
    public bool IsWritten => _state == Written;

    /// <summary>
    /// Gets a task that completes when the write is done, with <see cref="IsWritten"/>. For the writer and its tests;
    /// the grain never waits for it.
    /// </summary>
    /// <value>The task.</value>
    public Task<bool> Completion => _completion.Task;

    /// <summary>
    /// Records what came of the write, once.
    /// </summary>
    /// <param name="written">Whether the store answered it.</param>
    public void Complete(bool written)
    {
        if (Interlocked.CompareExchange(ref _state, written ? Written : NotWritten, Queued) == Queued)
        {
            _completion.SetResult(written);
        }
    }
}
