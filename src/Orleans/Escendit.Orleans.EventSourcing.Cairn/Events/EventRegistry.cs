// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Events;

using System.Text.Json;
using Escendit.Orleans.EventSourcing.Cairn.Aggregates;
using Escendit.Orleans.EventSourcing.Cairn.Upcasting;

/// <summary>
/// The events of one aggregate type: how each is written, and how each stored <c>type</c>, current or older, is read
/// and upcast to its current shape.
/// </summary>
/// <remarks>
/// Built only from a registration that passed the startup checks, and immutable after that, so it's safe to share
/// between activations.
/// </remarks>
internal sealed class EventRegistry
{
    private readonly Dictionary<Type, EventRegistration> _writers;
    private readonly Dictionary<string, Reader> _readers;
    private readonly Dictionary<string, int> _currentMajors;

    private EventRegistry(
        string aggregateType,
        Dictionary<Type, EventRegistration> writers,
        Dictionary<string, Reader> readers,
        Dictionary<string, int> currentMajors)
    {
        AggregateType = aggregateType;
        _writers = writers;
        _readers = readers;
        _currentMajors = currentMajors;
    }

    /// <summary>
    /// Gets the aggregate type, such as <c>sales.order</c>.
    /// </summary>
    /// <value>The aggregate type.</value>
    public string AggregateType { get; }

    /// <summary>
    /// Builds the registry of a registration that passed the startup checks.
    /// </summary>
    /// <param name="aggregateType">The aggregate type.</param>
    /// <param name="registration">The registration.</param>
    /// <returns>The registry.</returns>
    public static EventRegistry Create(string aggregateType, JournalAggregateRegistration registration)
    {
        var writers = new Dictionary<Type, EventRegistration>();
        var readers = new Dictionary<string, Reader>(StringComparer.Ordinal);
        var currentMajors = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var @event in registration.Events)
        {
            writers.TryAdd(@event.ClrType, @event);
            readers.TryAdd(@event.EventType, new Reader(@event.Deserialize, []));
            currentMajors.TryAdd(@event.TypeName.Name, @event.TypeName.Major);
        }

        foreach (var path in UpcasterPath.Resolve(registration))
        {
            if (path.StoredType is { } storedType)
            {
                readers.TryAdd(storedType.ToString(), new Reader(path.Steps[0].Deserialize, path.Steps));
            }
        }

        return new EventRegistry(aggregateType, writers, readers, currentMajors);
    }

    /// <summary>
    /// Writes an event as it's stored.
    /// </summary>
    /// <param name="event">The event, of a registered CLR type.</param>
    /// <returns>Its type, dataschema, and data.</returns>
    /// <exception cref="InvalidOperationException">The event's CLR type isn't registered.</exception>
    public SerializedEvent Serialize(object @event)
    {
        ArgumentNullException.ThrowIfNull(@event);
        var writer = GetWriter(@event);
        return new SerializedEvent(writer.EventType, writer.DataSchema, writer.Serialize(@event));
    }

    /// <summary>
    /// Puts an event in an envelope of its exact registered type, such as <c>JournalEnvelope&lt;OrderPlaced&gt;</c>.
    /// </summary>
    /// <param name="metadata">The event's metadata.</param>
    /// <param name="event">The event, of a registered CLR type, in its current shape.</param>
    /// <returns>The envelope, a <see cref="JournalEnvelope{TEvent}"/> of the event's CLR type.</returns>
    /// <exception cref="InvalidOperationException">The event's CLR type isn't registered.</exception>
    public object Envelop(EnvelopeMetadata metadata, object @event)
    {
        ArgumentNullException.ThrowIfNull(@event);
        return GetWriter(@event).Envelop(metadata, @event);
    }

    /// <summary>
    /// Reads a stored event, and upcasts it to its current shape. Older minors read into the current shape as they
    /// are.
    /// </summary>
    /// <param name="type">The stored CloudEvent <c>type</c>.</param>
    /// <param name="data">The stored <c>data</c>.</param>
    /// <returns>The event, in its current shape.</returns>
    /// <exception cref="InvalidOperationException">
    /// The type isn't registered or is a newer major than the current one, the data is missing or can't be read, or
    /// an upcaster failed.
    /// </exception>
    public object Deserialize(string type, ReadOnlyMemory<byte>? data)
    {
        ArgumentNullException.ThrowIfNull(type);
        if (!_readers.TryGetValue(type, out var reader))
        {
            throw new InvalidOperationException(DescribeUnknown(type));
        }

        if (data is not { } bytes)
        {
            throw new InvalidOperationException(
                $"The stored event of type '{type}' in the aggregate type '{AggregateType}' has no data.");
        }

        object? @event;
        try
        {
            @event = reader.Deserialize(bytes);
        }
        catch (JsonException exception)
        {
            throw new InvalidOperationException(
                $"The data of the stored event of type '{type}' in the aggregate type '{AggregateType}' can't be read.",
                exception);
        }

        @event = @event ?? throw new InvalidOperationException(
            $"The data of the stored event of type '{type}' in the aggregate type '{AggregateType}' is null.");
        foreach (var step in reader.Steps)
        {
            @event = Upcast(type, step, @event);
        }

        return @event;
    }

    private EventRegistration GetWriter(object @event) =>
        _writers.TryGetValue(@event.GetType(), out var writer)
            ? writer
            : throw new InvalidOperationException(
                $"The event type {@event.GetType()} isn't registered as an event of the aggregate type "
                + $"'{AggregateType}'.");

    private object Upcast(string type, UpcasterRegistration step, object @event)
    {
        object? upcast;
        try
        {
            upcast = step.Upcast(@event);
        }
        catch (Exception exception)
        {
            throw new InvalidOperationException(
                $"The upcaster from {step.From} to {step.To} failed on the stored event of type '{type}' in the "
                + $"aggregate type '{AggregateType}'.",
                exception);
        }

        return upcast ?? throw new InvalidOperationException(
            $"The upcaster from {step.From} to {step.To} returned null for the stored event of type '{type}' in the "
            + $"aggregate type '{AggregateType}'.");
    }

    private string DescribeUnknown(string type)
    {
        var prefix = $"The stored event type '{type}' of the aggregate type '{AggregateType}' ";
        if (EventTypeName.TryParse(type, out var name)
            && _currentMajors.TryGetValue(name.Value.Name, out var current)
            && name.Value.Major > current)
        {
            return prefix + $"is newer than the current v{current}: it was written by a newer build.";
        }

        return prefix + "isn't registered.";
    }

    // How one stored type is read: deserialized as stored, then upcast step by step.
    private sealed record Reader(
        Func<ReadOnlyMemory<byte>, object?> Deserialize,
        IReadOnlyList<UpcasterRegistration> Steps);
}
