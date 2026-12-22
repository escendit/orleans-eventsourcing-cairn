// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Hosting;

using Microsoft.Extensions.Diagnostics.HealthChecks;

/// <summary>
/// Reports the outcome of the journal validation at startup: unhealthy until it has passed, degraded when it passed
/// with warnings, such as excess rights, and healthy otherwise.
/// </summary>
/// <remarks>
/// It reports what the silo found when it started, and doesn't query the journal on each probe.
/// </remarks>
/// <param name="state">The outcome.</param>
internal sealed class JournalHealthCheck(JournalValidationState state) : IHealthCheck
{
    /// <summary>
    /// The name the check is registered under.
    /// </summary>
    public const string Name = "cairn-journal";

    /// <summary>
    /// Gets the tags the check is registered with: the startup and the readiness probes.
    /// </summary>
    /// <value>The tags.</value>
    public static IReadOnlyList<string> Tags { get; } = ["startup", "ready"];

    /// <inheritdoc />
    public Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        var current = state.Current;
        var result = current.Status switch
        {
            JournalValidationStatus.Pending => HealthCheckResult.Unhealthy("The journal hasn't been validated yet."),
            JournalValidationStatus.Passed when current.Messages.Count == 0 =>
                HealthCheckResult.Healthy("The journal can serve the silo."),
            JournalValidationStatus.Passed =>
                HealthCheckResult.Degraded(Describe("The journal can serve the silo, with warnings", current.Messages)),
            _ => HealthCheckResult.Unhealthy(Describe("The journal can't serve the silo", current.Messages)),
        };
        return Task.FromResult(result);
    }

    private static string Describe(string summary, IReadOnlyList<string> messages) =>
        $"{summary}:" + string.Concat(messages.Select(message => $"{Environment.NewLine}- {message}"));
}
