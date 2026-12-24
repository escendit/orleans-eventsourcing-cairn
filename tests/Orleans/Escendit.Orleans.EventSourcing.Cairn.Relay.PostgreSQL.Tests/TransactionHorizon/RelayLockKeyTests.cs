// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Relay.PostgreSQL.Tests.TransactionHorizon;

using Escendit.Orleans.EventSourcing.Cairn.Relay.PostgreSQL.TransactionHorizon;
using Xunit;

/// <summary>
/// Tests the advisory lock keys that claim a relay's aggregate types: stable across processes, distinct per relay and
/// aggregate type, and checked for collisions.
/// </summary>
public class RelayLockKeyTests
{
    /// <summary>
    /// The key is FNV-1a over <c>relay NUL aggregate type</c>, the same in every process and .NET version, and the
    /// class id is "CAIR".
    /// </summary>
    [Fact]
    public void GivenRelayAndAggregateTypeWhenDerivingTheKeyThenItIsStable()
    {
        Assert.Equal(0x43414952, RelayLockKey.ClassId);
        Assert.Equal(Fnv1a("orders-to-streams\0sales.order"), RelayLockKey.For("orders-to-streams", "sales.order"));
    }

    /// <summary>
    /// The NUL keeps the relay's name and the aggregate type apart, so moving a character from one to the other gives
    /// another key.
    /// </summary>
    [Fact]
    public void GivenShiftedNamesWhenDerivingTheKeysThenTheyDiffer()
    {
        Assert.NotEqual(RelayLockKey.For("orders", "sales.order"), RelayLockKey.For("orders-to-streams", "sales.order"));
        Assert.NotEqual(RelayLockKey.For("orders.", "sales"), RelayLockKey.For("orders", ".sales"));
    }

    /// <summary>
    /// Distinct aggregate types whose keys don't collide report no collision.
    /// </summary>
    [Fact]
    public void GivenDistinctKeysWhenFindingCollisionsThenFindsNone()
    {
        Assert.Empty(RelayLockKey.FindCollisions("orders-to-streams", ["sales.order", "sales.invoice", "sales.order"]));
    }

    /// <summary>
    /// Aggregate types whose keys collide are reported together.
    /// </summary>
    [Fact]
    public void GivenCollidingKeysWhenFindingCollisionsThenReportsThemTogether()
    {
        var (first, second) = FindCollidingPair("orders-to-streams");

        var collision = Assert.Single(RelayLockKey.FindCollisions("orders-to-streams", ["sales.order", second, first]));

        Assert.Equal([first, second], collision);
    }

    // Searches deterministic names until two collide: with 32-bit keys, one in about 2^16 names.
    private static (string First, string Second) FindCollidingPair(string relay)
    {
        Dictionary<int, string> seen = [];
        for (var i = 0; ; i++)
        {
            var aggregateType = $"sales.type{i}";
            if (seen.TryGetValue(RelayLockKey.For(relay, aggregateType), out var other))
            {
                return string.CompareOrdinal(other, aggregateType) < 0 ? (other, aggregateType) : (aggregateType, other);
            }

            seen[RelayLockKey.For(relay, aggregateType)] = aggregateType;
        }
    }

    private static int Fnv1a(string value)
    {
        var hash = 2166136261;
        foreach (var b in System.Text.Encoding.UTF8.GetBytes(value))
        {
            hash = unchecked((hash ^ b) * 16777619);
        }

        return unchecked((int)hash);
    }
}
