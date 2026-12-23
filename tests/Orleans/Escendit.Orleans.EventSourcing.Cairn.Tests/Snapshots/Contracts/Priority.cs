// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Tests.Snapshots.Contracts;

/// <summary>
/// A priority, written as its number.
/// </summary>
internal enum Priority
{
    /// <summary>
    /// Low.
    /// </summary>
    Low = 1,

    /// <summary>
    /// High.
    /// </summary>
    High = 2,
}
