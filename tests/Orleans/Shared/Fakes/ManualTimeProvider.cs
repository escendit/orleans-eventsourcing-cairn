// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Testing.Fakes;

using System.Threading.Channels;

/// <summary>
/// A clock that moves only when a test advances it, and whose timers fire only then, so code that waits on the
/// <see cref="TimeProvider"/>, such as <c>Task.Delay(delay, timeProvider)</c>, runs without the wall clock.
/// </summary>
/// <param name="start">The time the clock starts at.</param>
public sealed class ManualTimeProvider(DateTimeOffset start) : TimeProvider
{
    private readonly Lock _lock = new();
    private readonly List<ManualTimer> _timers = [];
    private readonly List<TimeSpan> _scheduled = [];
    private readonly Channel<TimeSpan> _armed = Channel.CreateUnbounded<TimeSpan>();
    private DateTimeOffset _now = start;

    /// <summary>
    /// Gets every due time a timer was armed with, in order.
    /// </summary>
    /// <value>The due times.</value>
    public IReadOnlyList<TimeSpan> Scheduled
    {
        get
        {
            lock (_lock)
            {
                return [.. _scheduled];
            }
        }
    }

    /// <inheritdoc />
    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    /// <inheritdoc />
    public override DateTimeOffset GetUtcNow()
    {
        lock (_lock)
        {
            return _now;
        }
    }

    /// <inheritdoc />
    public override long GetTimestamp() => GetUtcNow().UtcTicks;

    /// <inheritdoc />
    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var timer = new ManualTimer(this, callback, state);
        timer.Change(dueTime, period);
        return timer;
    }

    /// <summary>
    /// Waits until a timer is armed, or takes one armed already and not yet waited for.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The due time the timer was armed with.</returns>
    public ValueTask<TimeSpan> NextTimerAsync(CancellationToken cancellationToken) =>
        _armed.Reader.ReadAsync(cancellationToken);

    /// <summary>
    /// Takes a timer armed already and not yet waited for, without waiting.
    /// </summary>
    /// <param name="dueTime">The due time the timer was armed with.</param>
    /// <returns><see langword="true"/> when one was armed; otherwise <see langword="false"/>.</returns>
    public bool TryTakeArmed(out TimeSpan dueTime) => _armed.Reader.TryRead(out dueTime);

    /// <summary>
    /// Moves the clock on, and fires every timer that falls due.
    /// </summary>
    /// <param name="by">How far to move the clock.</param>
    public void Advance(TimeSpan by)
    {
        List<ManualTimer> due;
        lock (_lock)
        {
            _now += by;
            due = [.. _timers.Where(timer => timer.DueAt <= _now)];
            foreach (var timer in due)
            {
                _timers.Remove(timer);
            }
        }

        foreach (var timer in due)
        {
            timer.Fire();
        }
    }

    private void Arm(ManualTimer timer, TimeSpan dueTime)
    {
        lock (_lock)
        {
            _timers.Remove(timer);
            if (dueTime == Timeout.InfiniteTimeSpan)
            {
                return;
            }

            timer.DueAt = _now + dueTime;
            _timers.Add(timer);
            _scheduled.Add(dueTime);
        }

        _armed.Writer.TryWrite(dueTime);
    }

    private void Disarm(ManualTimer timer)
    {
        lock (_lock)
        {
            _timers.Remove(timer);
        }
    }

    // Fires once per arming: the periodic timers the code under test needs don't exist yet.
    private sealed class ManualTimer(ManualTimeProvider owner, TimerCallback callback, object? state) : ITimer
    {
        public DateTimeOffset DueAt { get; set; }

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            owner.Arm(this, dueTime);
            return true;
        }

        public void Fire() => callback(state);

        public void Dispose() => owner.Disarm(this);

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
