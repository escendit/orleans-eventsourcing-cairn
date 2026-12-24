// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Relay.Contract;

/// <summary>
/// An append whose transaction is still open, so a test chooses when it commits.
/// </summary>
public interface IPendingAppend : IAsyncDisposable
{
    /// <summary>
    /// Commits the append.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that completes when it's committed.</returns>
    Task CommitAsync(CancellationToken cancellationToken);
}
