// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Relay;

using System.Diagnostics.Metrics;
using Escendit.Orleans.EventSourcing.Cairn.Relay.Diagnostics;
using Escendit.Orleans.EventSourcing.Cairn.Relay.Hosting;
using Escendit.Orleans.EventSourcing.Cairn.Relay.Strategies;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

/// <summary>
/// Adds a relay, which publishes the journal's stored events to a broker, at least once and in order per stream, as a
/// hosted service on any generic host (see ADR 0007).
/// </summary>
public static class JournalRelayServiceCollectionExtensions
{
    /// <summary>
    /// Adds a relay with a name, a publisher, and a provider and strategy:
    /// <c>services.AddCairnRelay("orders-to-streams", relay => relay.WithPublisher&lt;...&gt;().UsePostgreSql(...))</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Each relay has its own progress, so two relays, such as to two brokers, run side by side. When it starts, the
    /// relay checks that its strategy declares at least <see cref="JournalRelayOptions.RequiredOrdering"/>, and fails
    /// the start if not. It runs its strategy's startup checks, and publishes nothing while one finds an error.
    /// </para>
    /// <para>
    /// It registers a health check named <c>cairn-relay:&lt;name&gt;</c>, tagged <c>startup</c> and <c>ready</c>:
    /// unhealthy until the startup checks pass and once the relay has stopped, degraded with their warnings or with a
    /// lag above <see cref="JournalRelayOptions.LagThreshold"/>, and healthy otherwise. The lag is a partition's time
    /// behind, from the oldest event read and not yet published, or, between two batches while more follow, from the
    /// newest one published, until it catches up. Add the health check service with <c>services.AddHealthChecks()</c>
    /// to report it.
    /// </para>
    /// <para>
    /// It claims the partitions it can, publishes each batch it reads, and acknowledges a batch only after it's
    /// published. A publish that fails is retried, the whole batch, with exponential backoff up to a cap.
    /// </para>
    /// </remarks>
    /// <param name="services">The services.</param>
    /// <param name="name">The relay's name, unique among the host's relays.</param>
    /// <param name="configure">Sets the relay's publisher and strategy, and its options.</param>
    /// <returns>The same services, for chaining.</returns>
    /// <exception cref="ArgumentException"><paramref name="name"/> is empty or white space.</exception>
    /// <exception cref="InvalidOperationException">
    /// A relay of that name is added already, or <paramref name="configure"/> sets no publisher or no strategy.
    /// </exception>
    public static IServiceCollection AddCairnRelay(
        this IServiceCollection services,
        string name,
        Action<JournalRelayBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(configure);
        if (services.Any(descriptor =>
                descriptor.ServiceType == typeof(JournalRelayName)
                && descriptor.ImplementationInstance is JournalRelayName added
                && string.Equals(added.Name, name, StringComparison.Ordinal)))
        {
            throw new InvalidOperationException($"A relay named '{name}' is added already: relay names are unique.");
        }

        var builder = new JournalRelayBuilder(name, services);
        configure(builder);
        if (!builder.HasPublisher)
        {
            throw new InvalidOperationException(
                $"The relay '{name}' has no publisher: call relay.WithPublisher<...>().");
        }

        if (!builder.HasStrategy)
        {
            throw new InvalidOperationException(
                $"The relay '{name}' has no provider and strategy: call a provider's method, such as "
                + "relay.UsePostgreSql(...).");
        }

        services.AddSingleton(new JournalRelayName(name));
        services.AddKeyedSingleton(name, new JournalRelayState());
        services.AddMetrics();
        services.TryAddSingleton(provider => new JournalRelayTelemetry(
            provider.GetRequiredService<IMeterFactory>(),
            provider.GetService<TimeProvider>() ?? TimeProvider.System));
        services.AddOptions<JournalRelayOptions>(name);
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IValidateOptions<JournalRelayOptions>, JournalRelayOptionsValidator>());
        services.AddSingleton<IHostedService>(provider => CreateService(provider, name));

        // Only the registration: the host adds the health check service, and whatever reports it, with
        // AddHealthChecks(), and no hosted service of its own runs beside the relay's.
        services.Configure<HealthCheckServiceOptions>(options => options.Registrations.Add(new HealthCheckRegistration(
            JournalRelayHealthCheck.Name(name),
            provider => CreateHealthCheck(provider, name),
            failureStatus: null,
            JournalRelayHealthCheck.Tags)));
        return services;
    }

    private static JournalRelayHealthCheck CreateHealthCheck(IServiceProvider provider, string name) =>
        new(
            name,
            provider.GetRequiredKeyedService<JournalRelayState>(name),
            provider.GetRequiredService<IOptionsMonitor<JournalRelayOptions>>().Get(name),
            provider.GetService<TimeProvider>() ?? TimeProvider.System);

    private static JournalRelayService CreateService(IServiceProvider provider, string name)
    {
        var logger = provider.GetService<ILoggerFactory>()?.CreateLogger<JournalRelayService>()
            ?? NullLogger<JournalRelayService>.Instance;
        return new JournalRelayService(
            name,
            provider.GetRequiredKeyedService<IJournalRelayStrategy>(name),
            provider.GetRequiredKeyedService<IJournalEventPublisher>(name),
            provider.GetRequiredService<IOptionsMonitor<JournalRelayOptions>>().Get(name),
            provider.GetRequiredKeyedService<JournalRelayState>(name),
            provider.GetRequiredService<JournalRelayTelemetry>(),
            provider.GetService<TimeProvider>() ?? TimeProvider.System,
            logger);
    }
}
