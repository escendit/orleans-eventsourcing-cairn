// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn;

using Escendit.Orleans.EventSourcing.Cairn.Aggregates;
using Escendit.Orleans.EventSourcing.Cairn.Diagnostics;
using Escendit.Orleans.EventSourcing.Cairn.Hosting;
using global::Orleans;
using global::Orleans.Hosting;
using global::Orleans.Runtime;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;

/// <summary>
/// Registers the event journal on a silo.
/// </summary>
public static class EventJournalSiloBuilderExtensions
{
    /// <summary>
    /// Registers what every journal aggregate of the silo shares: the options, the clock, the event id generator, and
    /// the journal validation at startup.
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
    /// <para>
    /// When the silo starts, the journal is validated too: the aggregate registrations, and, for the aggregates under
    /// <c>CustomStorage</c>, the journal itself, through the store's <see cref="Journal.IJournalValidator"/>. A
    /// problem stops the silo; see <see cref="EventJournalOptions.PrivilegeCheck"/> and
    /// <see cref="EventJournalOptions.StartupRetryTimeout"/>.
    /// </para>
    /// <para>
    /// The outcome is reported by the health check <c>cairn-journal</c>, tagged <c>startup</c> and <c>ready</c>:
    /// unhealthy until the journal has been validated or when it failed, degraded when it passed with warnings, and
    /// healthy otherwise. It reports what the silo found when it started, and doesn't query the journal on each probe.
    /// </para>
    /// <para>
    /// The journal's appends and reads are traced by the <c>ActivitySource</c>
    /// <see cref="CairnTelemetry.ActivitySourceName"/>, measured by the <c>Meter</c> <see cref="CairnTelemetry.MeterName"/>
    /// (created through the silo's <c>IMeterFactory</c>), and logged. None of them carries the organization, the
    /// aggregate id, or an event's data.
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
        silo.Services.AddMetrics();
        silo.Services.AddLogging();
        silo.Services.TryAddSingleton<JournalTelemetry>();
        silo.Services.TryAddSingleton<JournalValidationState>();
        silo.Services.TryAddSingleton<JournalSnapshotWriter>();
        silo.Services.TryAddEnumerable(ServiceDescriptor.Singleton<ILifecycleParticipant<ISiloLifecycle>, JournalSnapshotWriter>(
            provider => provider.GetRequiredService<JournalSnapshotWriter>()));
        silo.Services.TryAddEnumerable(
            ServiceDescriptor.Singleton<ILifecycleParticipant<ISiloLifecycle>, JournalStartupValidator>());
        silo.Services.AddHealthChecks();
        silo.Services.Configure<HealthCheckServiceOptions>(options =>
        {
            // Once, however often AddEventJournal is called: health check names must be unique.
            if (options.Registrations.All(registration => registration.Name != JournalHealthCheck.Name))
            {
                options.Registrations.Add(new HealthCheckRegistration(
                    JournalHealthCheck.Name,
                    provider => new JournalHealthCheck(provider.GetRequiredService<JournalValidationState>()),
                    failureStatus: null,
                    JournalHealthCheck.Tags));
            }
        });
        return silo;
    }
}
