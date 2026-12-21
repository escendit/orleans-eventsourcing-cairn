// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Testing.Conflicts;

using global::Orleans;

/// <summary>
/// What a conflict probe grain saw: its view of the account, and how Orleans called its storage.
/// </summary>
[GenerateSerializer]
[Alias("cairn.testing.conflicts.report")]
public sealed record ConflictProbeReport
{
    /// <summary>
    /// Gets the grain's confirmed version.
    /// </summary>
    /// <value>The version.</value>
    [Id(0)]
    public required int Version { get; init; }

    /// <summary>
    /// Gets the grain's confirmed balance.
    /// </summary>
    /// <value>The balance.</value>
    [Id(1)]
    public required int Balance { get; init; }

    /// <summary>
    /// Gets how many times a withdrawal command's decision ran on this grain.
    /// </summary>
    /// <value>The number of decisions.</value>
    [Id(2)]
    public required int CommandExecutions { get; init; }

    /// <summary>
    /// Gets every call Orleans made to <c>ApplyUpdatesToStorage</c>, in order.
    /// </summary>
    /// <value>The calls.</value>
    [Id(3)]
    public required IReadOnlyList<StorageCall> StorageCalls { get; init; }

    /// <summary>
    /// Gets what the first <c>RaiseConditionalEvent</c> returned, if one ran.
    /// </summary>
    /// <value>The result, or <see langword="null"/>.</value>
    [Id(4)]
    public bool? FirstConditionalRaiseResult { get; init; }

    /// <summary>
    /// Gets the grain's version right after a <c>RaiseConditionalEvent</c> returned <see langword="false"/>, before
    /// <c>RefreshNow</c>.
    /// </summary>
    /// <value>The version, or <see langword="null"/> if no conditional raise failed.</value>
    [Id(5)]
    public int? VersionAfterFailedConditionalRaise { get; init; }
}
