// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Relay.Contract;

using Escendit.Orleans.EventSourcing.Cairn.Relay.Strategies;

/// <summary>
/// Reads a claim's batches on the journal's manual clock: it moves the clock on whenever the claim waits for events,
/// and can tell that the claim found nothing.
/// </summary>
/// <remarks>
/// It keeps one pending read of the clock's timers, so no timer it waited for is missed by the next wait. Before it
/// asks for the next batch, it drops the timers armed while the test held the last one: the claim may wait on its
/// own then, such as to measure, and those waits aren't a wait for events.
/// </remarks>
public sealed class ClaimReader : IAsyncDisposable
{
    private readonly IRelayContractJournal _journal;
    private readonly CancellationTokenSource _reading;
    private readonly IAsyncEnumerator<RelayBatch> _batches;
    private Task<bool>? _next;
    private Task<TimeSpan>? _timer;
    private bool _waiting;

    /// <summary>
    /// Initializes a new instance of the <see cref="ClaimReader"/> class.
    /// </summary>
    /// <param name="journal">The journal, whose clock the claim waits on.</param>
    /// <param name="claim">The claim.</param>
    /// <param name="cancellationToken">The test's cancellation token.</param>
    public ClaimReader(IRelayContractJournal journal, IRelayClaim claim, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(claim);
        _journal = journal;
        _reading = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _batches = claim.ReadAsync(_reading.Token).GetAsyncEnumerator(_reading.Token);
    }

    /// <summary>
    /// Reads the next batch, moving the clock on while the claim waits for one.
    /// </summary>
    /// <returns>The batch.</returns>
    public async Task<RelayBatch> NextAsync()
    {
        _next ??= AskForNext();
        while (true)
        {
            if (_waiting)
            {
                _waiting = false;
                _journal.Time.Advance(_journal.PollDelay);
            }

            _timer ??= _journal.Time.NextTimerAsync(_reading.Token).AsTask();
            if (await Task.WhenAny(_next, _timer) == _next)
            {
                var read = await _next;
                _next = null;
                return read ? _batches.Current : throw new InvalidOperationException("The claim stopped reading.");
            }

            _waiting = await _timer == _journal.PollDelay;
            _timer = null;
        }
    }

    /// <summary>
    /// Reads events until there are as many as asked for.
    /// </summary>
    /// <param name="count">How many events.</param>
    /// <returns>The batches that hold them.</returns>
    public async Task<IReadOnlyList<RelayBatch>> ReadEventsAsync(int count)
    {
        List<RelayBatch> batches = [];
        while (batches.Sum(batch => batch.Events.Count) < count)
        {
            batches.Add(await NextAsync());
        }

        return batches;
    }

    /// <summary>
    /// Waits until the claim waits for events, having found none, and returns whether it found none: a read that
    /// returned a batch first returns <see langword="false"/>.
    /// </summary>
    /// <returns><see langword="true"/> when the claim found nothing to read.</returns>
    public async Task<bool> FindsNothingAsync()
    {
        _next ??= AskForNext();
        while (!_waiting)
        {
            _timer ??= _journal.Time.NextTimerAsync(_reading.Token).AsTask();
            if (await Task.WhenAny(_next, _timer) == _next)
            {
                return false;
            }

            _waiting = await _timer == _journal.PollDelay;
            _timer = null;
        }

        return !_next.IsCompleted;
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await _reading.CancelAsync();
        try
        {
            if (_next is not null)
            {
                await _next;
            }
        }
        catch (OperationCanceledException)
        {
            // Cancelled, as asked.
        }

        await _batches.DisposeAsync();
        _reading.Dispose();
    }

    // Asks the claim for its next batch, once the timers armed while the last was held are dropped: the claim isn't
    // reading then, so none of them is a wait for events. A timer read still pending has taken none.
    private Task<bool> AskForNext()
    {
        if (_timer is { IsCompleted: true })
        {
            _timer = null;
        }

        while (_journal.Time.TryTakeArmed(out _))
        {
        }

        _waiting = false;
        return _batches.MoveNextAsync().AsTask();
    }
}
