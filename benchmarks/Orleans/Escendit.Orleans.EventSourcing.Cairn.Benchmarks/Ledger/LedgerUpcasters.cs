// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Benchmarks.Ledger;

/// <summary>
/// The upcasters of the <c>bench.ledger</c> aggregate. Pure, and one major each.
/// </summary>
public static class LedgerUpcasters
{
    /// <summary>
    /// The unit of every event stored before it had one.
    /// </summary>
    public const string DefaultUnit = "EUR";

    /// <summary>
    /// Upcasts <c>noted.v1</c> to <c>noted.v2</c>.
    /// </summary>
    /// <param name="v1">The stored event.</param>
    /// <returns>The next major.</returns>
    public static Noted ToV2(NotedV1 v1)
    {
        ArgumentNullException.ThrowIfNull(v1);
        return new Noted(v1.Amount, v1.Memo, DefaultUnit);
    }

    /// <summary>
    /// Upcasts <c>moved.v1</c> to <c>moved.v2</c>.
    /// </summary>
    /// <param name="v1">The stored event.</param>
    /// <returns>The next major.</returns>
    public static MovedV2 ToV2(MovedV1 v1)
    {
        ArgumentNullException.ThrowIfNull(v1);
        return new MovedV2(v1.Amount, v1.Memo, DefaultUnit);
    }

    /// <summary>
    /// Upcasts <c>moved.v2</c> to <c>moved.v3</c>.
    /// </summary>
    /// <param name="v2">The stored event, or the one upcast from an older major.</param>
    /// <returns>The next major.</returns>
    public static MovedV3 ToV3(MovedV2 v2)
    {
        ArgumentNullException.ThrowIfNull(v2);
        return new MovedV3(v2.Amount * 100, v2.Memo, v2.Unit);
    }

    /// <summary>
    /// Upcasts <c>moved.v3</c> to <c>moved.v4</c>.
    /// </summary>
    /// <param name="v3">The stored event, or the one upcast from an older major.</param>
    /// <returns>The next major.</returns>
    public static Moved ToV4(MovedV3 v3)
    {
        ArgumentNullException.ThrowIfNull(v3);
        return new Moved(v3.Minor, v3.Memo, v3.Unit);
    }
}
