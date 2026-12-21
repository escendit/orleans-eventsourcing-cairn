// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Upcasting;

using Escendit.Orleans.EventSourcing.Cairn.Events;

/// <summary>
/// Where one upcaster leads: the chain of steps from its source to an event's current shape, and so the stored
/// <c>type</c> of its source.
/// </summary>
/// <param name="Steps">The upcasters, from this one to the last, which produces <paramref name="Target"/>.</param>
/// <param name="Target">The current shape the chain ends at, or <see langword="null"/> if it doesn't end at one.</param>
/// <param name="StoredType">
/// The stored <c>type</c> of the first step's source: the target's type, one major lower per step. Or
/// <see langword="null"/> when <paramref name="Problem"/> is set.
/// </param>
/// <param name="Problem">Why the chain doesn't lead to a current shape, or <see langword="null"/>.</param>
internal sealed record UpcasterPath(
    IReadOnlyList<UpcasterRegistration> Steps,
    EventRegistration? Target,
    EventTypeName? StoredType,
    string? Problem)
{
    /// <summary>
    /// Follows every upcaster of a registration to the current shape it leads to.
    /// </summary>
    /// <remarks>
    /// Where a CLR type is registered twice, as an event or as an upcaster's source, the first registration is
    /// followed; the startup checks report the duplicate.
    /// </remarks>
    /// <param name="registration">The registration.</param>
    /// <returns>One path per upcaster, in registration order.</returns>
    public static IReadOnlyList<UpcasterPath> Resolve(JournalAggregateRegistration registration)
    {
        var events = new Dictionary<Type, EventRegistration>();
        foreach (var @event in registration.Events)
        {
            events.TryAdd(@event.ClrType, @event);
        }

        var upcasters = new Dictionary<Type, UpcasterRegistration>();
        foreach (var upcaster in registration.Upcasters)
        {
            upcasters.TryAdd(upcaster.From, upcaster);
        }

        return [.. registration.Upcasters.Select(upcaster => Follow(upcaster, events, upcasters))];
    }

    private static UpcasterPath Follow(
        UpcasterRegistration first,
        Dictionary<Type, EventRegistration> events,
        Dictionary<Type, UpcasterRegistration> upcasters)
    {
        List<UpcasterRegistration> steps = [first];
        HashSet<Type> seen = [first.From];
        while (true)
        {
            var last = steps[^1];
            if (events.TryGetValue(last.To, out var target))
            {
                return WithTarget(steps, target);
            }

            if (!upcasters.TryGetValue(last.To, out var next))
            {
                var dangling = $"the upcaster from {first.From} leads to {last.To}, which is neither registered as an "
                    + "event nor upcast further";
                return new UpcasterPath(steps, null, null, dangling);
            }

            if (!seen.Add(next.From))
            {
                return new UpcasterPath(steps, null, null, $"the upcaster from {first.From} leads back to {next.From}, a cycle");
            }

            steps.Add(next);
        }
    }

    private static UpcasterPath WithTarget(List<UpcasterRegistration> steps, EventRegistration target)
    {
        // The builder only accepts a type that parses.
        var current = EventTypeName.TryParse(target.EventType, out var parsed)
            ? parsed.Value
            : throw new InvalidOperationException($"The type '{target.EventType}' doesn't end in a major.");
        var major = current.Major - steps.Count;
        if (major >= 1)
        {
            return new UpcasterPath(steps, target, current with { Major = major }, null);
        }

        var belowV1 = $"the upcaster from {steps[0].From} is {steps.Count} step(s) from {target.ClrType}, stored as "
            + $"'{target.EventType}', which would put it below v1";
        return new UpcasterPath(steps, target, null, belowV1);
    }
}
