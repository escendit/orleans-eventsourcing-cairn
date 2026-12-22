// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Tests.Fakes;

using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using Escendit.Orleans.EventSourcing.Cairn.Journal;

/// <summary>
/// A journal store that can't be reached: every append and every read fails with the error it was given.
/// </summary>
/// <param name="error">The error.</param>
internal sealed class FailingJournalStore(Exception error) : IJournalStore
{
    /// <inheritdoc />
    public Task<bool> AppendAsync(
        JournalStreamId stream,
        int expectedVersion,
        IReadOnlyList<JournalEvent> events,
        CancellationToken cancellationToken) =>
        Task.FromException<bool>(error);

    /// <inheritdoc />
    public async IAsyncEnumerable<RecordedJournalEvent> ReadAsync(
        JournalStreamId stream,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await Task.Yield();
        ExceptionDispatchInfo.Throw(error);
        yield break;
    }
}
