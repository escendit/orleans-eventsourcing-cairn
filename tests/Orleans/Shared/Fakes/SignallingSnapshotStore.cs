// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Testing.Fakes;

using System.Threading.Channels;
using Escendit.Orleans.EventSourcing.Cairn.Journal;

/// <summary>
/// A snapshot store that passes every call to another one, and signals each snapshot write when it's done, failed
/// ones too, so a test waits for a background write explicitly, never on a delay. Writes can be held until released.
/// </summary>
/// <param name="inner">The store the calls go to.</param>
public sealed class SignallingSnapshotStore(IJournalSnapshotStore inner) : IJournalSnapshotStore
{
    private readonly Channel<(JournalStreamId Stream, JournalSnapshot Snapshot, bool Written)> _writes =
        Channel.CreateUnbounded<(JournalStreamId, JournalSnapshot, bool)>();

    private TaskCompletionSource _gate = Open();

    /// <summary>
    /// Holds every write that starts from now on until <see cref="Release"/>.
    /// </summary>
    public void Hold() => _gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>
    /// Lets the held writes, and every write from now on, go to the store.
    /// </summary>
    public void Release() => _gate.TrySetResult();

    /// <summary>
    /// Waits for the next snapshot write to be done.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The stream, the snapshot, and whether the store wrote it: <see langword="false"/> when it failed.</returns>
    public async Task<(JournalStreamId Stream, JournalSnapshot Snapshot, bool Written)> NextWriteAsync(
        CancellationToken cancellationToken) =>
        await _writes.Reader.ReadAsync(cancellationToken);

    /// <summary>
    /// Tells whether a snapshot write is done that wasn't waited for yet.
    /// </summary>
    /// <returns><see langword="true"/> if one is.</returns>
    public bool HasWrite() => _writes.Reader.Count > 0;

    /// <inheritdoc />
    public Task<JournalSnapshotRead> ReadSnapshotAsync(
        JournalStreamId stream,
        int stateVersion,
        string stateHash,
        CancellationToken cancellationToken) =>
        inner.ReadSnapshotAsync(stream, stateVersion, stateHash, cancellationToken);

    /// <inheritdoc />
    public IAsyncEnumerable<RecordedJournalEvent> ReadAfterAsync(
        JournalStreamId stream,
        int version,
        CancellationToken cancellationToken) =>
        inner.ReadAfterAsync(stream, version, cancellationToken);

    /// <inheritdoc />
    public async Task<bool> WriteSnapshotAsync(
        JournalStreamId stream,
        JournalSnapshot snapshot,
        CancellationToken cancellationToken)
    {
        await _gate.Task.WaitAsync(cancellationToken);
        bool written;
        try
        {
            written = await inner.WriteSnapshotAsync(stream, snapshot, cancellationToken);
        }
        catch
        {
            _writes.Writer.TryWrite((stream, snapshot, false));
            throw;
        }

        _writes.Writer.TryWrite((stream, snapshot, written));
        return written;
    }

    private static TaskCompletionSource Open()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        gate.SetResult();
        return gate;
    }
}
