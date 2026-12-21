// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Tests.Sales;

using Escendit.Orleans.EventSourcing.Cairn.Events;
using Escendit.Orleans.EventSourcing.Cairn.Testing.Sales;

/// <summary>
/// Builds the <c>sales.order</c> registration and registry the tests share, or variants of them.
/// </summary>
internal static class SalesOrderRegistrations
{
    /// <summary>
    /// Builds a registration of <see cref="SalesOrderGrain"/>.
    /// </summary>
    /// <param name="configure">Configures it, or <see langword="null"/> for <see cref="SalesOrderRegistration"/>.</param>
    /// <returns>The registration.</returns>
    public static JournalAggregateRegistration Build(Action<JournalAggregateBuilder>? configure = null) =>
        Build<SalesOrderGrain>(configure ?? SalesOrderRegistration.Configure);

    /// <summary>
    /// Builds a registration of a grain.
    /// </summary>
    /// <typeparam name="TGrain">The grain.</typeparam>
    /// <param name="configure">Configures it.</param>
    /// <returns>The registration.</returns>
    public static JournalAggregateRegistration Build<TGrain>(Action<JournalAggregateBuilder> configure)
    {
        var builder = new JournalAggregateBuilder(typeof(TGrain));
        configure(builder);
        return builder.Build();
    }

    /// <summary>
    /// Builds the registry of <see cref="SalesOrderGrain"/>.
    /// </summary>
    /// <param name="configure">Configures it, or <see langword="null"/> for <see cref="SalesOrderRegistration"/>.</param>
    /// <returns>The registry.</returns>
    public static EventRegistry Registry(Action<JournalAggregateBuilder>? configure = null) =>
        EventRegistry.Create(SalesOrderRegistration.AggregateType, Build(configure));
}
