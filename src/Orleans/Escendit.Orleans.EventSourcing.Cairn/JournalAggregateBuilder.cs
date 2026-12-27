// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn;

using System.Buffers;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Escendit.Orleans.EventSourcing.Cairn.Events;
using Escendit.Orleans.EventSourcing.Cairn.Snapshots;
using Escendit.Orleans.EventSourcing.Cairn.Upcasting;

/// <summary>
/// Configures how a journaled grain's events are stored: the current shape of each event, and the upcasters that
/// bring older majors up to date when they're read.
/// </summary>
/// <remarks>
/// <para>
/// An event's stored identity is its CloudEvent <c>type</c>, whose trailing <c>v&lt;N&gt;</c> is its major version. A
/// new minor version (a new optional property) needs nothing here: older minors deserialize into the current type. A
/// breaking change is a new major, with an upcaster from the previous one.
/// </para>
/// <para>
/// Malformed arguments throw at once. Problems between registrations (an unregistered event type, a missing upcaster,
/// a <c>type</c> used twice) are reported together when the silo starts, and stop it.
/// </para>
/// </remarks>
public sealed class JournalAggregateBuilder
{
    /// <summary>
    /// The number of events past its last snapshot an activation takes another, unless <see cref="WithSnapshots"/>
    /// sets another.
    /// </summary>
    public const int DefaultSnapshotEvery = 1_000;

    private readonly Type _grainType;
    private readonly List<EventRegistration> _events = [];
    private readonly List<UpcasterRegistration> _upcasters = [];
    private SnapshotRegistration? _snapshots;

    /// <summary>
    /// Initializes a new instance of the <see cref="JournalAggregateBuilder"/> class.
    /// </summary>
    /// <param name="grainType">The grain the events belong to.</param>
    internal JournalAggregateBuilder(Type grainType)
    {
        _grainType = grainType;
    }

    /// <summary>
    /// Registers the current shape of one event.
    /// </summary>
    /// <typeparam name="TEvent">The event's CLR type, which derives from the grain's event base type.</typeparam>
    /// <param name="typeInfo">The event's source-generated System.Text.Json metadata.</param>
    /// <param name="type">
    /// The CloudEvent <c>type</c> it's stored as, ending in its major: <c>com.example.sales.order.placed.v2</c>.
    /// </param>
    /// <param name="dataschema">
    /// The CloudEvent <c>dataschema</c> it's stored with, an absolute URI that names the current minor, such as
    /// <c>https://example.com/schemas/sales/order/placed/v2.1.json</c>.
    /// </param>
    /// <returns>The same builder, for chaining.</returns>
    /// <exception cref="ArgumentException">
    /// <paramref name="type"/> doesn't end in <c>.v&lt;N&gt;</c> (<c>N</c> from 1, no leading zero), or either string
    /// is empty or holds white space, a NUL, or a lone surrogate; or <paramref name="dataschema"/> isn't an absolute
    /// URI.
    /// </exception>
    public JournalAggregateBuilder WithEvent<TEvent>(JsonTypeInfo<TEvent> typeInfo, string type, string dataschema)
        where TEvent : class, IJournalEvent
    {
        ArgumentNullException.ThrowIfNull(typeInfo);
        ArgumentException.ThrowIfNullOrWhiteSpace(type);
        ArgumentException.ThrowIfNullOrWhiteSpace(dataschema);
        var typeName = ParseType(type);
        CheckDataSchema(dataschema);
        _events.Add(new EventRegistration(
            typeof(TEvent),
            typeName,
            dataschema,
            @event => JsonSerializer.SerializeToUtf8Bytes((TEvent)@event, typeInfo),
            data => JsonSerializer.Deserialize(data.Span, typeInfo),
            (metadata, @event) => JournalEnvelope.Create((TEvent)@event, metadata)));
        return this;
    }

    /// <summary>
    /// Registers an upcaster: one step from an older major to the next.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The stored <c>type</c> of <typeparamref name="TFrom"/> is the type of <typeparamref name="TTo"/> one major lower:
    /// with <c>OrderPlaced</c> stored as <c>…placed.v2</c>, <c>WithUpcaster&lt;OrderPlacedV1, OrderPlaced&gt;</c>
    /// reads <c>…placed.v1</c>. <typeparamref name="TTo"/> is either registered with <see cref="WithEvent"/>, or the
    /// source of the next upcaster.
    /// </para>
    /// <para>
    /// An upcaster is pure: the stored event in, the next major out. No I/O, clock, services, or randomness, and no
    /// exception for a valid event. Never change one once it's released: a stored event must always upcast the same
    /// way.
    /// </para>
    /// </remarks>
    /// <typeparam name="TFrom">
    /// The older major's CLR type: a standalone type that implements <see cref="IJournalEvent"/>, not one that derives
    /// from the grain's event base type.
    /// </typeparam>
    /// <typeparam name="TTo">The next major's CLR type.</typeparam>
    /// <param name="typeInfo">The older major's source-generated System.Text.Json metadata.</param>
    /// <param name="upcast">Turns an event of the older major into the next one.</param>
    /// <returns>The same builder, for chaining.</returns>
    public JournalAggregateBuilder WithUpcaster<TFrom, TTo>(JsonTypeInfo<TFrom> typeInfo, Func<TFrom, TTo> upcast)
        where TFrom : IJournalEvent
        where TTo : IJournalEvent
    {
        ArgumentNullException.ThrowIfNull(typeInfo);
        ArgumentNullException.ThrowIfNull(upcast);
        _upcasters.Add(new UpcasterRegistration(
            typeof(TFrom),
            typeof(TTo),
            data => JsonSerializer.Deserialize(data.Span, typeInfo),
            stored => upcast((TFrom)stored)));
        return this;
    }

    /// <summary>
    /// Turns snapshots on for the aggregate: its activations read the latest snapshot of the state and only the
    /// events after it, instead of the whole stream.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A snapshot is a cache of the confirmed state, never the source of truth. It's read only if it was written with
    /// the same <paramref name="stateVersion"/> and the same JSON contract of <typeparamref name="TState"/>, at an event
    /// that's still stored; otherwise the stream is replayed from its first event, and the snapshot written again.
    /// </para>
    /// <para>
    /// <typeparamref name="TState"/> must round-trip through its JSON: applying the same events to a state and to its
    /// deserialized copy gives the same state. Raise <paramref name="stateVersion"/> when what <c>Apply</c> makes of an
    /// event changes, or when a custom <c>JsonConverter</c> in the state writes different JSON; a change to the
    /// state's JSON shape is noticed without it.
    /// </para>
    /// <para>
    /// Under <c>LogStorage</c>, snapshots don't apply, and the registration is ignored.
    /// </para>
    /// </remarks>
    /// <typeparam name="TState">The grain's state.</typeparam>
    /// <param name="typeInfo">The state's source-generated System.Text.Json metadata.</param>
    /// <param name="stateVersion">The state's version, from 1.</param>
    /// <param name="every">
    /// How many events past its last snapshot an activation takes another, from 1: <see cref="DefaultSnapshotEvery"/>
    /// unless set.
    /// </param>
    /// <returns>The same builder, for chaining.</returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="stateVersion"/> or <paramref name="every"/> is less than 1.
    /// </exception>
    /// <exception cref="InvalidOperationException">Snapshots are already registered for the aggregate.</exception>
    public JournalAggregateBuilder WithSnapshots<TState>(
        JsonTypeInfo<TState> typeInfo,
        int stateVersion,
        int every = DefaultSnapshotEvery)
        where TState : class
    {
        ArgumentNullException.ThrowIfNull(typeInfo);
        ArgumentOutOfRangeException.ThrowIfLessThan(stateVersion, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(every, 1);
        if (_snapshots is not null)
        {
            throw new InvalidOperationException(
                $"Snapshots are already registered for the grain {_grainType}: call WithSnapshots once.");
        }

        _snapshots = new SnapshotRegistration(
            typeof(TState),
            stateVersion,
            every,
            typeInfo,
            state => JsonSerializer.SerializeToUtf8Bytes((TState)state, typeInfo),
            data => JsonSerializer.Deserialize(data.Span, typeInfo));
        return this;
    }

    /// <summary>
    /// Returns what was configured.
    /// </summary>
    /// <returns>The registration.</returns>
    internal JournalAggregateRegistration Build() => new(_grainType, [.. _events], [.. _upcasters], _snapshots);

    private static EventTypeName ParseType(string type, [CallerArgumentExpression(nameof(type))] string? name = null)
    {
        CheckText(type, name);
        return EventTypeName.TryParse(type, out var parsed)
            ? parsed.Value
            : throw new ArgumentException(
                $"The type '{type}' must end in '.v<major>', with a major from 1 and no leading zero, after a name.",
                name);
    }

    private static void CheckDataSchema(
        string dataschema,
        [CallerArgumentExpression(nameof(dataschema))] string? name = null)
    {
        CheckText(dataschema, name);

        // On Unix, .NET reads a path such as "/schemas/x.json" as an implicit file URI, so the scheme must be written.
        if (!Uri.TryCreate(dataschema, UriKind.Absolute, out var uri)
            || !uri.OriginalString.StartsWith($"{uri.Scheme}:", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException($"The dataschema '{dataschema}' must be an absolute URI.", name);
        }
    }

    // A type and a dataschema are stored in text columns and never hold white space (see JournalEventGuard). Each is
    // read as Unicode scalar values, so a surrogate pair is one character, and a lone surrogate fails to decode.
    private static void CheckText(string value, string? name)
    {
        var rest = value.AsSpan();
        while (!rest.IsEmpty)
        {
            if (Rune.DecodeFromUtf16(rest, out var rune, out var consumed) != OperationStatus.Done)
            {
                throw new ArgumentException("The value must hold no lone surrogate, which has no UTF-8 form.", name);
            }

            if (Rune.IsWhiteSpace(rune) || rune.Value == 0)
            {
                throw new ArgumentException("The value must hold no white space and no NUL.", name);
            }

            rest = rest[consumed..];
        }
    }
}
