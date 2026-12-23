// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Benchmarks.Infrastructure;

using System.Diagnostics.Metrics;
using Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Counts a silo's background snapshot writes from its <c>cairn.snapshot.writes</c> metric, by outcome, and tells
/// when a number of them is done: written, failed, or dropped. So a benchmark waits for the queue to drain, never on
/// a delay.
/// </summary>
public sealed class SnapshotWriteCounter : IDisposable
{
    private readonly MeterListener _listener;
    private readonly Lock _gate = new();
    private int _expected;
    private int _done;
    private TaskCompletionSource _drained = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>
    /// Initializes a new instance of the <see cref="SnapshotWriteCounter"/> class, listening to a silo's metrics.
    /// </summary>
    /// <param name="silo">The silo.</param>
    public SnapshotWriteCounter(LedgerSilo silo)
    {
        ArgumentNullException.ThrowIfNull(silo);
        var meterFactory = silo.Cluster.Silos[0].ServiceProvider.GetRequiredService<IMeterFactory>();
        _listener = new MeterListener
        {
            InstrumentPublished = (instrument, listener) =>
            {
                if (ReferenceEquals(instrument.Meter.Scope, meterFactory)
                    && instrument.Meter.Name == CairnTelemetry.MeterName
                    && instrument.Name == "cairn.snapshot.writes")
                {
                    listener.EnableMeasurementEvents(instrument);
                }
            },
        };
        _listener.SetMeasurementEventCallback<long>((_, value, tags, _) => Record(value, tags));
        _listener.Start();
    }

    /// <summary>
    /// Gets the number of background writes the store answered since <see cref="Expect"/>.
    /// </summary>
    /// <value>The number written.</value>
    public int Written { get; private set; }

    /// <summary>
    /// Gets the number of background writes that failed since <see cref="Expect"/>.
    /// </summary>
    /// <value>The number failed.</value>
    public int Failed { get; private set; }

    /// <summary>
    /// Gets the number of background writes dropped since <see cref="Expect"/>.
    /// </summary>
    /// <value>The number dropped.</value>
    public int Dropped { get; private set; }

    /// <summary>
    /// Starts counting again, for a number of background writes to come.
    /// </summary>
    /// <param name="writes">The number of background writes the next wave queues, or tries to.</param>
    public void Expect(int writes)
    {
        lock (_gate)
        {
            (_expected, _done, Written, Failed, Dropped) = (writes, 0, 0, 0, 0);
            _drained = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        }
    }

    /// <summary>
    /// Waits until every expected background write is done.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that completes when they're done.</returns>
    public Task WaitAsync(CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            return _drained.Task.WaitAsync(cancellationToken);
        }
    }

    /// <inheritdoc />
    public void Dispose() => _listener.Dispose();

    private void Record(long value, ReadOnlySpan<KeyValuePair<string, object?>> tags)
    {
        string? reason = null;
        string? outcome = null;
        foreach (var tag in tags)
        {
            switch (tag.Key)
            {
                case "cairn.snapshot.reason":
                    reason = tag.Value as string;
                    break;
                case "cairn.snapshot.write.outcome":
                    outcome = tag.Value as string;
                    break;
                default:
                    break;
            }
        }

        if (reason != "read")
        {
            return;
        }

        lock (_gate)
        {
            switch (outcome)
            {
                case "written":
                    Written += (int)value;
                    break;
                case "dropped":
                    Dropped += (int)value;
                    break;
                default:
                    Failed += (int)value;
                    break;
            }

            _done += (int)value;
            if (_done >= _expected)
            {
                _drained.TrySetResult();
            }
        }
    }
}
