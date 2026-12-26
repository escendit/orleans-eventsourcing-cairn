// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Relay.Hosting;

using Microsoft.Extensions.Diagnostics.HealthChecks;

/// <summary>
/// Reports one relay instance's health (ADR 0008): unhealthy until its startup checks pass, and once it has stopped;
/// degraded when they passed with warnings, or when a partition it holds is further behind than
/// <see cref="JournalRelayOptions.LagThreshold"/>; and healthy otherwise.
/// </summary>
/// <remarks>
/// It reports what the relay found, and doesn't query the journal on each probe. The lag (ADR 0010) is the time since
/// the oldest event the relay read and hasn't acknowledged was recorded, so a publish that keeps failing shows as a
/// lag that grows. Between two batches, while the strategy said more follows (<see cref="Strategies.RelayBatch.HasMore"/>),
/// it's the time since the newest event acknowledged was recorded, so a relay behind a backlog is reported on every
/// probe until it catches up. An event held behind the transaction horizon isn't read yet, so it doesn't show here:
/// the horizon's own measures report it.
/// </remarks>
/// <param name="relay">The relay's name.</param>
/// <param name="state">The relay's state.</param>
/// <param name="options">The relay's options.</param>
/// <param name="timeProvider">The clock the lag is measured with.</param>
internal sealed class JournalRelayHealthCheck(
    string relay,
    JournalRelayState state,
    JournalRelayOptions options,
    TimeProvider timeProvider) : IHealthCheck
{
    /// <summary>
    /// The prefix of the name each relay's check is registered under, followed by the relay's name.
    /// </summary>
    public const string NamePrefix = "cairn-relay:";

    /// <summary>
    /// Gets the tags the check is registered with: the startup and the readiness probes.
    /// </summary>
    /// <value>The tags.</value>
    public static IReadOnlyList<string> Tags { get; } = ["startup", "ready"];

    /// <summary>
    /// Returns the name a relay's check is registered under.
    /// </summary>
    /// <param name="relay">The relay's name.</param>
    /// <returns>The name, such as <c>cairn-relay:orders-to-streams</c>.</returns>
    public static string Name(string relay) => NamePrefix + relay;

    /// <inheritdoc />
    public Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        if (state.IsStopped)
        {
            return Task.FromResult(HealthCheckResult.Unhealthy($"The relay '{relay}' has stopped: it publishes nothing."));
        }

        var result = state.ValidationStatus switch
        {
            JournalRelayValidationStatus.Pending =>
                HealthCheckResult.Unhealthy($"The relay '{relay}' hasn't finished its startup checks yet."),
            JournalRelayValidationStatus.Failed =>
                HealthCheckResult.Unhealthy(Describe($"The relay '{relay}' publishes nothing", state.ValidationMessages)),
            _ => CheckRelaying(),
        };
        return Task.FromResult(result);
    }

    private static string Describe(string summary, IEnumerable<string> messages) =>
        $"{summary}:" + string.Concat(messages.Select(message => $"{Environment.NewLine}- {message}"));

    private HealthCheckResult CheckRelaying()
    {
        List<string> warnings = [.. state.ValidationMessages];
        if (options.LagThreshold is { } threshold)
        {
            var now = timeProvider.GetUtcNow();
            foreach (var (partition, recordedAt) in state.Behind.OrderBy(entry => entry.Key, StringComparer.Ordinal))
            {
                var lag = now - recordedAt;
                if (lag > threshold)
                {
                    warnings.Add($"{partition}: {lag} behind, more than {threshold}.");
                }
            }
        }

        return warnings.Count == 0
            ? HealthCheckResult.Healthy($"The relay '{relay}' relays.")
            : HealthCheckResult.Degraded(Describe($"The relay '{relay}' relays, with warnings", warnings));
    }
}
