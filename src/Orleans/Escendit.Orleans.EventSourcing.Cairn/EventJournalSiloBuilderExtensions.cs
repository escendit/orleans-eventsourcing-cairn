// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn;

using Escendit.Orleans.EventSourcing.Cairn.Aggregates;
using global::Orleans.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

/// <summary>
/// Registers the event journal on a silo.
/// </summary>
public static class EventJournalSiloBuilderExtensions
{
    /// <summary>
    /// Registers what every journal aggregate of the silo shares: the options, the clock, and the event id generator.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Call it next to the log-consistency provider the aggregates name, such as
    /// <c>AddCustomStorageBasedLogConsistencyProvider("Journal")</c>, and register each aggregate's events with
    /// <c>services.AddJournalAggregate&lt;TGrain&gt;(…)</c>. Under <c>CustomStorage</c>, register the journal store too,
    /// such as with <c>AddCairnPostgreSqlJournal()</c>.
    /// </para>
    /// <para>
    /// The clock is <see cref="TimeProvider.System"/>, and ids are UUIDv7s, unless a <see cref="TimeProvider"/> or an
    /// <see cref="IJournalEventIdGenerator"/> is registered already. The options are validated when the silo starts.
    /// </para>
    /// </remarks>
    /// <param name="silo">The silo.</param>
    /// <param name="configure">Configures the options; <see cref="EventJournalOptions.Source"/> is required.</param>
    /// <returns>The same silo, for chaining.</returns>
    public static ISiloBuilder AddEventJournal(this ISiloBuilder silo, Action<EventJournalOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(silo);
        ArgumentNullException.ThrowIfNull(configure);

        silo.Services.AddOptions<EventJournalOptions>().Configure(configure).ValidateOnStart();
        silo.Services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IValidateOptions<EventJournalOptions>, EventJournalOptionsValidator>());
        silo.Services.TryAddSingleton(TimeProvider.System);
        silo.Services.TryAddSingleton<IJournalEventIdGenerator, UuidV7JournalEventIdGenerator>();
        return silo;
    }
}
