// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Relay;

using Escendit.Orleans.EventSourcing.Cairn.Testing.Fakes;

/// <summary>
/// Moves a manual clock on as soon as a timer is armed on it, so a relay that waits between polls, retries, and
/// claim cycles runs without the wall clock and without a test stepping each wait.
/// </summary>
public sealed class ClockPump : IAsyncDisposable
{
    private readonly CancellationTokenSource _stopping;
    private readonly Task _pumping;

    /// <summary>
    /// Initializes a new instance of the <see cref="ClockPump"/> class, and starts it.
    /// </summary>
    /// <param name="time">The clock.</param>
    /// <param name="cancellationToken">The test's cancellation token.</param>
    public ClockPump(ManualTimeProvider time, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(time);
        _stopping = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _pumping = PumpAsync(time, _stopping.Token);
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await _stopping.CancelAsync();
        try
        {
            await _pumping;
        }
        catch (OperationCanceledException)
        {
            // Stopped, as asked.
        }

        _stopping.Dispose();
    }

    private static async Task PumpAsync(ManualTimeProvider time, CancellationToken cancellationToken)
    {
        while (true)
        {
            time.Advance(await time.NextTimerAsync(cancellationToken));
        }
    }
}
