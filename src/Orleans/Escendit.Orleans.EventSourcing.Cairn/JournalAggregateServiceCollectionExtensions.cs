// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn;

using Escendit.Orleans.EventSourcing.Cairn.Events;
using Escendit.Orleans.EventSourcing.Cairn.Hosting;
using global::Orleans;
using global::Orleans.Runtime;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

/// <summary>
/// Registers journal aggregates: how a journaled grain's events are stored and upcast.
/// </summary>
public static class JournalAggregateServiceCollectionExtensions
{
    /// <summary>
    /// Registers how a journaled grain's events are stored: the current shape of each, and the upcasters from older
    /// majors.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The grain names its aggregate type with <see cref="AggregateAttribute"/>, and derives from
    /// <see cref="JournaledAggregate{TState, TEvent}"/> with an event base type of its own. Register what the silo's
    /// aggregates share with <c>AddEventJournal</c> on the silo builder.
    /// </para>
    /// <para>
    /// The registrations of every grain are checked together when the silo starts: every event type registered, a
    /// path from every older major to the current one, no <c>type</c> mapped to two CLR types, and no aggregate type
    /// used by two grains. A problem stops the silo, with a message that lists every problem found.
    /// </para>
    /// </remarks>
    /// <typeparam name="TGrain">The grain.</typeparam>
    /// <param name="services">The silo's services.</param>
    /// <param name="configure">Registers the grain's events and upcasters. Runs once, straight away.</param>
    /// <returns>The same services, for chaining.</returns>
    public static IServiceCollection AddJournalAggregate<TGrain>(
        this IServiceCollection services,
        Action<JournalAggregateBuilder> configure)
        where TGrain : global::Orleans.Grain
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configure);

        var builder = new JournalAggregateBuilder(typeof(TGrain));
        configure(builder);
        services.AddSingleton(builder.Build());
        services.TryAddSingleton(provider =>
            JournalAggregateCatalog.Create(provider.GetServices<JournalAggregateRegistration>()));
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<ILifecycleParticipant<ISiloLifecycle>, JournalAggregateStartupValidator>());
        return services;
    }
}
