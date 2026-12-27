// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Events;

using System.CodeDom.Compiler;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using Escendit.Orleans.EventSourcing.Cairn.Upcasting;

/// <summary>
/// The checks a silo runs on its journal aggregates before it becomes active. Pure: the registrations in, every
/// problem out, so a misconfigured silo reports all of them at once.
/// </summary>
/// <remarks>
/// <list type="number">
/// <item>Each grain has <see cref="AggregateAttribute"/>, and is a <c>JournaledAggregate&lt;TState, TEvent&gt;</c>
/// whose <c>TEvent</c> is an event base type of its own, not <see cref="IJournalEvent"/> itself. Its snapshots, if it
/// takes them, are of its <c>TState</c>.</item>
/// <item>Every concrete <c>TEvent</c> in <c>TEvent</c>'s assembly is registered, every registered event is a
/// <c>TEvent</c>, and no upcaster's source is one. A grain whose <c>Apply</c> the Cairn source generator wrote
/// registers only events of <c>TEvent</c>'s assembly, the ones its dispatch has cases for.</item>
/// <item>Every older major of every event has a path of upcasters to its current shape.</item>
/// <item>No <c>type</c> is mapped to two CLR types, in any aggregate of the silo.</item>
/// <item>No aggregate type is used by two grains, and no grain is registered twice.</item>
/// </list>
/// </remarks>
internal static class JournalAggregateChecks
{
    private const string Silo = "Journal aggregates";

    // The tool of the GeneratedCode attribute on the Apply the Cairn source generator writes: ApplyGenerator.Tool. The
    // checks tests of a grain with a generated Apply fail if the two differ.
    private const string GeneratorTool = "Escendit.Orleans.EventSourcing.Cairn.Generators";

    /// <summary>
    /// Checks every registration of a silo.
    /// </summary>
    /// <param name="registrations">The registrations, one per <c>AddJournalAggregate</c> call.</param>
    /// <returns>Every problem found, or none.</returns>
    public static IReadOnlyList<string> Check(IReadOnlyList<JournalAggregateRegistration> registrations)
    {
        ArgumentNullException.ThrowIfNull(registrations);
        List<string> problems = [];
        var types = new Dictionary<string, SortedSet<string>>(StringComparer.Ordinal);
        foreach (var registration in registrations)
        {
            var subject = Describe(registration.GrainType);
            var paths = UpcasterPath.Resolve(registration);
            problems.AddRange(CheckGrain(registration).Select(problem => $"{subject}: {problem}"));
            problems.AddRange(CheckEvents(registration).Select(problem => $"{subject}: {problem}"));
            problems.AddRange(CheckUpcasters(registration, paths).Select(problem => $"{subject}: {problem}"));
            CollectTypes(registration, paths, types);
        }

        problems.AddRange(
            types
                .Where(type => type.Value.Count > 1)
                .OrderBy(type => type.Key, StringComparer.Ordinal)
                .Select(type => $"{Silo}: the type '{type.Key}' is mapped to more than one CLR type: "
                    + string.Join(", ", type.Value)));
        problems.AddRange(CheckGrains(registrations).Select(problem => $"{Silo}: {problem}"));
        return problems;
    }

    /// <summary>
    /// Finds a grain's aggregate type, from its <see cref="AggregateAttribute"/>.
    /// </summary>
    /// <param name="grainType">The grain.</param>
    /// <returns>The aggregate type, or <see langword="null"/> if the grain has no attribute.</returns>
    public static string? FindAggregateType(Type grainType) =>
        grainType.GetCustomAttribute<AggregateAttribute>(inherit: false)?.Name;

    /// <summary>
    /// Finds a grain's event base type: the <c>TEvent</c> of the <c>JournaledAggregate&lt;TState, TEvent&gt;</c> it
    /// derives from.
    /// </summary>
    /// <param name="grainType">The grain.</param>
    /// <returns>The event base type, or <see langword="null"/> if the grain isn't a journal aggregate.</returns>
    public static Type? FindEventBase(Type grainType) => FindTypeArguments(grainType)?[1];

    /// <summary>
    /// Finds a grain's state type: the <c>TState</c> of the <c>JournaledAggregate&lt;TState, TEvent&gt;</c> it
    /// derives from.
    /// </summary>
    /// <param name="grainType">The grain.</param>
    /// <returns>The state type, or <see langword="null"/> if the grain isn't a journal aggregate.</returns>
    public static Type? FindStateType(Type grainType) => FindTypeArguments(grainType)?[0];

    /// <summary>
    /// Lists the types of an assembly that load. When some fail, such as one that needs a dependency that isn't
    /// deployed, the others are still listed: a type that fails to load may not be an event at all.
    /// </summary>
    /// <param name="assembly">The assembly.</param>
    /// <returns>Its types that load.</returns>
    internal static IReadOnlyList<Type> LoadableTypes(Assembly assembly)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException exception)
        {
            return [.. exception.Types.OfType<Type>()];
        }
    }

    private static string Describe(Type grainType) =>
        FindAggregateType(grainType) is { } aggregateType
            ? $"{grainType} (aggregate type '{aggregateType}')"
            : $"{grainType}";

    // Check 1: the grain names its aggregate type, raises events of a type of its own, and snapshots its own state.
    private static IEnumerable<string> CheckGrain(JournalAggregateRegistration registration)
    {
        var aggregateType = FindAggregateType(registration.GrainType);
        if (aggregateType is null)
        {
            yield return "has no [Aggregate], which names the aggregate type its events are stored under";
        }
        else if (string.IsNullOrWhiteSpace(aggregateType) || aggregateType.Any(char.IsWhiteSpace))
        {
            yield return $"the aggregate type '{aggregateType}' is empty or holds white space";
        }

        // JournaledAggregate's constraint makes every event base type implement IJournalEvent.
        var eventBase = FindEventBase(registration.GrainType);
        if (eventBase is null)
        {
            yield return "isn't a JournaledAggregate<TState, TEvent>";
        }
        else if (eventBase == typeof(IJournalEvent))
        {
            yield return $"its event type is {typeof(IJournalEvent)} itself: derive from "
                + "JournaledAggregate<TState, TEvent> with an event base type of your own that implements it";
        }

        // The state's JsonTypeInfo writes and reads its snapshots, so it must be for the grain's TState.
        if (registration.Snapshots is { } snapshots
            && FindStateType(registration.GrainType) is { } stateType
            && snapshots.StateType != stateType)
        {
            yield return $"registers snapshots of {snapshots.StateType}, but its state is {stateType}: pass the "
                + $"JsonTypeInfo of {stateType.Name} to WithSnapshots";
        }
    }

    // The TState and TEvent of the JournaledAggregate<TState, TEvent> a grain derives from.
    private static Type[]? FindTypeArguments(Type grainType)
    {
        for (var type = grainType; type is not null; type = type.BaseType)
        {
            if (IsJournaledAggregate(type))
            {
                return type.GetGenericArguments();
            }
        }

        return null;
    }

    // Check 2: every event of the grain's event base type is registered, every registered event is one, and no
    // upcaster's source is one, since an older major is never raised.
    private static IEnumerable<string> CheckEvents(JournalAggregateRegistration registration)
    {
        var repeated = registration.Events
            .GroupBy(@event => @event.ClrType)
            .Where(clrType => clrType.Count() > 1)
            .Select(clrType => clrType.Key);
        foreach (var clrType in repeated)
        {
            yield return $"the event {clrType} is registered more than once";
        }

        var registered = registration.Events.Select(@event => @event.ClrType).ToHashSet();

        var eventBase = FindEventBase(registration.GrainType);
        if (eventBase is null || eventBase == typeof(IJournalEvent))
        {
            yield break;
        }

        var foreign = registered.Where(clrType => !eventBase.IsAssignableFrom(clrType));
        foreach (var clrType in foreign.OrderBy(Name, StringComparer.Ordinal))
        {
            yield return $"the event {clrType} isn't a {eventBase}";
        }

        // The generator wrote the dispatch from the events of the event base type's assembly, so an event from
        // another assembly would reach none of its cases, and its Apply would throw.
        if (HasGeneratedApply(registration.GrainType, eventBase))
        {
            var elsewhere = registered.Where(clrType =>
                eventBase.IsAssignableFrom(clrType) && clrType.Assembly != eventBase.Assembly);
            foreach (var clrType in elsewhere.OrderBy(Name, StringComparer.Ordinal))
            {
                yield return $"the event {clrType} isn't in the assembly of {eventBase}, "
                    + $"{eventBase.Assembly.GetName().Name}, so the Apply the Cairn source generator wrote has no case for "
                    + "it: declare it in that assembly, or override Apply";
            }
        }

        var sources = registration.Upcasters.Select(upcaster => upcaster.From).ToHashSet();
        foreach (var clrType in sources.Where(eventBase.IsAssignableFrom).OrderBy(Name, StringComparer.Ordinal))
        {
            yield return $"the upcaster source {clrType} derives from {eventBase}: an older major is only read and "
                + "upcast, never raised, so it implements IJournalEvent on its own";
        }

        var unregistered = ConcreteTypes(eventBase)
            .Where(clrType => !registered.Contains(clrType) && !sources.Contains(clrType));
        foreach (var clrType in unregistered)
        {
            yield return $"the event type {clrType} isn't registered";
        }
    }

    // Check 3: every upcaster leads to a current shape, and every older major of every event has one that does.
    private static IEnumerable<string> CheckUpcasters(
        JournalAggregateRegistration registration,
        IReadOnlyList<UpcasterPath> paths) =>
        CheckUpcasterSources(registration)
            .Concat(paths.Select(path => path.Problem).OfType<string>())
            .Concat(CheckOlderMajors(registration, paths));

    // Each upcaster's source has one upcaster, and isn't also registered as an event.
    private static IEnumerable<string> CheckUpcasterSources(JournalAggregateRegistration registration)
    {
        var events = registration.Events.Select(@event => @event.ClrType).ToHashSet();
        HashSet<Type> sources = [];
        foreach (var source in registration.Upcasters.Select(upcaster => upcaster.From))
        {
            if (!sources.Add(source))
            {
                yield return $"{source} has more than one upcaster";
            }

            if (events.Contains(source))
            {
                yield return $"{source} is registered both as an event and as an upcaster's source";
            }
        }
    }

    // Every older major of every event, from v1, has a path of upcasters to that event.
    private static IEnumerable<string> CheckOlderMajors(
        JournalAggregateRegistration registration,
        IReadOnlyList<UpcasterPath> paths)
    {
        foreach (var @event in registration.Events.DistinctBy(@event => @event.ClrType))
        {
            for (var older = @event.TypeName.Previous; older is { } major; older = major.Previous)
            {
                if (!paths.Any(path => path.StoredType == major && path.Target == @event))
                {
                    yield return $"there's no upcaster path from '{major}' to '{@event.EventType}' ({@event.ClrType})";
                }
            }
        }
    }

    // Check 4 collects every type a registration maps, current or older, across the silo.
    private static void CollectTypes(
        JournalAggregateRegistration registration,
        IReadOnlyList<UpcasterPath> paths,
        Dictionary<string, SortedSet<string>> types)
    {
        var mappings = registration.Events
            .Select(@event => (Type: @event.EventType, ClrType: @event.ClrType))
            .Concat(paths
                .Where(path => path.StoredType is not null)
                .Select(path => (Type: path.StoredType!.Value.ToString(), ClrType: path.Steps[0].From)));
        foreach (var (type, clrType) in mappings)
        {
            if (!types.TryGetValue(type, out var clrTypes))
            {
                clrTypes = new SortedSet<string>(StringComparer.Ordinal);
                types.Add(type, clrTypes);
            }

            clrTypes.Add(Name(clrType));
        }
    }

    // Check 5: one registration per grain, and one grain per aggregate type.
    private static IEnumerable<string> CheckGrains(IReadOnlyList<JournalAggregateRegistration> registrations)
    {
        var repeated = registrations.GroupBy(registration => registration.GrainType).Where(grain => grain.Count() > 1);
        foreach (var grain in repeated)
        {
            yield return $"the grain {grain.Key} is registered more than once";
        }

        var aggregates = registrations
            .Select(registration => registration.GrainType)
            .Distinct()
            .Select(grainType => (GrainType: grainType, AggregateType: FindAggregateType(grainType)))
            .Where(grain => grain.AggregateType is not null)
            .GroupBy(grain => grain.AggregateType!, StringComparer.Ordinal)
            .Where(aggregate => aggregate.Count() > 1)
            .OrderBy(aggregate => aggregate.Key, StringComparer.Ordinal);
        foreach (var aggregate in aggregates)
        {
            yield return $"the aggregate type '{aggregate.Key}' is used by more than one grain: "
                + string.Join(", ", aggregate.Select(grain => Name(grain.GrainType)).Order(StringComparer.Ordinal));
        }
    }

    // Whether the Apply a grain runs, its own or the nearest base class's, is the one the Cairn source generator wrote.
    [SuppressMessage(
        "Major Code Smell",
        "S3011:Reflection should not be used to increase accessibility of classes, methods, or fields",
        Justification = "False positive: the generated Apply is protected, so finding it needs NonPublic; only its GeneratedCode attribute is read, and the method is never invoked.")]
    private static bool HasGeneratedApply(Type grainType, Type eventBase)
    {
        if (FindStateType(grainType) is not { } stateType)
        {
            return false;
        }

        Type[] parameters = [stateType, typeof(IJournalEnvelope<>).MakeGenericType(eventBase)];
        for (var type = grainType; type is not null && !IsJournaledAggregate(type); type = type.BaseType)
        {
            var apply = type.GetMethod(
                "Apply",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly,
                parameters);
            if (apply is not null)
            {
                return apply.GetCustomAttribute<GeneratedCodeAttribute>()?.Tool == GeneratorTool;
            }
        }

        return false;
    }

    private static bool IsJournaledAggregate(Type type) =>
        type.IsGenericType && type.GetGenericTypeDefinition() == typeof(JournaledAggregate<,>);

    // The concrete types of an event base type in its own assembly, in name order.
    private static IEnumerable<Type> ConcreteTypes(Type eventBase) =>
        LoadableTypes(eventBase.Assembly)
            .Where(type => type is { IsAbstract: false, IsInterface: false, ContainsGenericParameters: false })
            .Where(eventBase.IsAssignableFrom)
            .OrderBy(Name, StringComparer.Ordinal);

    private static string Name(Type type) => type.ToString();
}
