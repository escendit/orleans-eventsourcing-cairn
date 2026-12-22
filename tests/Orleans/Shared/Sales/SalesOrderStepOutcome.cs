// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Testing.Sales;

/// <summary>
/// The outcome of one step of <see cref="SalesOrderScenario"/>.
/// </summary>
public enum SalesOrderStepOutcome
{
    /// <summary>
    /// The call returned.
    /// </summary>
    Accepted,

    /// <summary>
    /// The command refused, with an <see cref="InvalidOperationException"/>.
    /// </summary>
    Rejected,
}
