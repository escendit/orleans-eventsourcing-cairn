// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Events;

using Escendit.Orleans.EventSourcing.Cairn.Snapshots;

/// <summary>
/// The event registries and snapshot settings of every journal aggregate of a silo, built once its registrations
/// pass the startup checks.
/// </summary>
internal sealed class JournalAggregateCatalog
{
    private readonly Dictionary<Type, EventRegistry> _registries;
    private readonly Dictionary<Type, SnapshotSettings> _snapshots;

    private JournalAggregateCatalog(Dictionary<Type, EventRegistry> registries, Dictionary<Type, SnapshotSettings> snapshots)
    {
        _registries = registries;
        _snapshots = snapshots;
    }

    /// <summary>
    /// Checks the registrations, and builds the registry of each, and the snapshot settings of each that takes
    /// snapshots.
    /// </summary>
    /// <param name="registrations">The registrations, one per <c>AddJournalAggregate</c> call.</param>
    /// <returns>The catalog.</returns>
    /// <exception cref="InvalidOperationException">The checks found a problem; the message lists every one.</exception>
    public static JournalAggregateCatalog Create(IEnumerable<JournalAggregateRegistration> registrations)
    {
        ArgumentNullException.ThrowIfNull(registrations);
        IReadOnlyList<JournalAggregateRegistration> all = [.. registrations];
        var problems = JournalAggregateChecks.Check(all);
        if (problems.Count > 0)
        {
            throw new InvalidOperationException(
                $"The journal aggregates are misconfigured ({problems.Count} problem(s)):"
                + string.Concat(problems.Select(problem => $"{Environment.NewLine}- {problem}")));
        }

        // The checks passed, so every grain has an aggregate type and is registered once. The hash of each state's
        // contract is computed here, once, when the silo starts.
        return new JournalAggregateCatalog(
            all.ToDictionary(
                registration => registration.GrainType,
                registration => EventRegistry.Create(
                    JournalAggregateChecks.FindAggregateType(registration.GrainType)!,
                    registration)),
            all.Where(registration => registration.Snapshots is not null).ToDictionary(
                registration => registration.GrainType,
                registration => SnapshotSettings.Create(registration.Snapshots!)));
    }

    /// <summary>
    /// Gets the registry of a grain.
    /// </summary>
    /// <param name="grainType">The grain.</param>
    /// <returns>Its registry.</returns>
    /// <exception cref="InvalidOperationException">The grain isn't registered with <c>AddJournalAggregate</c>.</exception>
    public EventRegistry GetRegistry(Type grainType)
    {
        ArgumentNullException.ThrowIfNull(grainType);
        return _registries.TryGetValue(grainType, out var registry)
            ? registry
            : throw new InvalidOperationException(
                $"The grain {grainType} isn't registered: call AddJournalAggregate<{grainType.Name}> on the silo's "
                + "services.");
    }

    /// <summary>
    /// Gets the snapshot settings of a grain.
    /// </summary>
    /// <param name="grainType">The grain.</param>
    /// <returns>Its settings, or <see langword="null"/> when it takes no snapshots.</returns>
    /// <exception cref="InvalidOperationException">The grain isn't registered with <c>AddJournalAggregate</c>.</exception>
    public SnapshotSettings? GetSnapshots(Type grainType)
    {
        _ = GetRegistry(grainType);
        return _snapshots.GetValueOrDefault(grainType);
    }
}
