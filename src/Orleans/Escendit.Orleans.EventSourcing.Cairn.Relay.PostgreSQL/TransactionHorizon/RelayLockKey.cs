// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Relay.PostgreSQL.TransactionHorizon;

using System.Text;

/// <summary>
/// The key of the session advisory lock that claims one relay's aggregate type:
/// <c>pg_try_advisory_lock(ClassId, For(relay, aggregateType))</c> (see ADR 0007).
/// </summary>
/// <remarks>
/// The second half is a 32-bit hash, FNV-1a over the UTF-8 bytes of the relay's name, a NUL, and the aggregate type,
/// so it's the same in every process and every .NET version. Two aggregate types of one relay whose keys collide
/// would starve one of them, so the strategy refuses to relay them (see <see cref="FindCollisions"/>).
/// </remarks>
internal static class RelayLockKey
{
    /// <summary>
    /// The first half of every key Cairn's relay locks, "CAIR" in ASCII, so its locks stand apart from an
    /// application's.
    /// </summary>
    public const int ClassId = 0x43414952;

    private const uint OffsetBasis = 2166136261;

    private const uint Prime = 16777619;

    /// <summary>
    /// Returns the second half of the key of a relay's aggregate type.
    /// </summary>
    /// <param name="relay">The relay's name.</param>
    /// <param name="aggregateType">The aggregate type.</param>
    /// <returns>The key.</returns>
    public static int For(string relay, string aggregateType)
    {
        var hash = OffsetBasis;
        foreach (var value in Encoding.UTF8.GetBytes($"{relay}\0{aggregateType}"))
        {
            hash = unchecked((hash ^ value) * Prime);
        }

        return unchecked((int)hash);
    }

    /// <summary>
    /// Finds the aggregate types of a relay whose keys collide.
    /// </summary>
    /// <param name="relay">The relay's name.</param>
    /// <param name="aggregateTypes">The aggregate types.</param>
    /// <returns>Each group of two or more aggregate types that share a key, in order.</returns>
    public static IReadOnlyList<IReadOnlyList<string>> FindCollisions(string relay, IEnumerable<string> aggregateTypes) =>
        [
            .. aggregateTypes
                .Distinct(StringComparer.Ordinal)
                .GroupBy(aggregateType => For(relay, aggregateType))
                .Where(group => group.Skip(1).Any())
                .Select(group => (IReadOnlyList<string>)[.. group.Order(StringComparer.Ordinal)])
                .OrderBy(group => group[0], StringComparer.Ordinal),
        ];
}
