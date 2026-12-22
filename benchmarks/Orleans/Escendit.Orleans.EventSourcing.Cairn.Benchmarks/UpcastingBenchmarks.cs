// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Benchmarks;

using BenchmarkDotNet.Attributes;
using Escendit.Orleans.EventSourcing.Cairn.Benchmarks.Infrastructure;
using Escendit.Orleans.EventSourcing.Cairn.Benchmarks.Ledger;
using Escendit.Orleans.EventSourcing.Cairn.Events;

/// <summary>
/// Upcasting cost per event, with no database: reading a stored event into its current shape through the aggregate's
/// event registry, as an activation does for each event. The baseline is an event stored at its current major; the
/// others are stored one and three majors back. Every result is per event.
/// </summary>
[MemoryDiagnoser]
public class UpcastingBenchmarks
{
    private const int EventsPerInvoke = 1_000;

    private EventRegistry? _registry;
    private ReadOnlyMemory<byte> _posted;
    private ReadOnlyMemory<byte> _noted;
    private ReadOnlyMemory<byte> _moved;

    private EventRegistry Registry => _registry ?? throw new InvalidOperationException("Not set up.");

    /// <summary>
    /// Builds the registry from the aggregate's registration, and the stored data of each event type.
    /// </summary>
    [GlobalSetup]
    public void SetUp()
    {
        var builder = new JournalAggregateBuilder(typeof(LedgerGrain));
        LedgerRegistration.Configure(builder);
        _registry = EventRegistry.Create(LedgerRegistration.AggregateType, builder.Build());
        _posted = JournalSeeder.Data(LedgerRegistration.PostedType);
        _noted = JournalSeeder.Data(LedgerRegistration.NotedV1Type);
        _moved = JournalSeeder.Data(LedgerRegistration.MovedV1Type);
    }

    /// <summary>
    /// Reads <c>posted.v1</c>, the current major: deserialization only.
    /// </summary>
    /// <returns>The last event read.</returns>
    [Benchmark(Baseline = true, OperationsPerInvoke = EventsPerInvoke)]
    public object NoUpcaster() => Read(LedgerRegistration.PostedType, _posted);

    /// <summary>
    /// Reads <c>noted.v1</c>, and upcasts it one step to <c>noted.v2</c>.
    /// </summary>
    /// <returns>The last event read.</returns>
    [Benchmark(OperationsPerInvoke = EventsPerInvoke)]
    public object OneStep() => Read(LedgerRegistration.NotedV1Type, _noted);

    /// <summary>
    /// Reads <c>moved.v1</c>, and upcasts it three steps to <c>moved.v4</c>.
    /// </summary>
    /// <returns>The last event read.</returns>
    [Benchmark(OperationsPerInvoke = EventsPerInvoke)]
    public object ThreeSteps() => Read(LedgerRegistration.MovedV1Type, _moved);

    private object Read(string type, ReadOnlyMemory<byte> data)
    {
        var registry = Registry;
        object @event = null!;
        for (var i = 0; i < EventsPerInvoke; i++)
        {
            @event = registry.Deserialize(type, data);
        }

        return @event;
    }
}
