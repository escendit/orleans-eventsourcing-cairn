// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Tests.Hosting;

using Escendit.Orleans.EventSourcing.Cairn.Hosting;
using Escendit.Orleans.EventSourcing.Cairn.Tests.Fakes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using Xunit;

/// <summary>
/// Tests <see cref="JournalHealthCheck"/>: it reports the outcome of the journal validation at startup, and
/// <c>AddEventJournal</c> registers it once, tagged for the startup and readiness probes.
/// </summary>
public class JournalHealthCheckTests
{
    /// <summary>
    /// Before the validation has run, the journal isn't known to serve the silo.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenPendingValidationWhenCheckingThenIsUnhealthy()
    {
        var result = await CheckAsync(new JournalValidationState());

        Assert.Equal(HealthStatus.Unhealthy, result.Status);
        Assert.Contains("hasn't been validated", result.Description, StringComparison.Ordinal);
    }

    /// <summary>
    /// A validation that passed without warnings is healthy.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenPassedValidationWhenCheckingThenIsHealthy()
    {
        var state = new JournalValidationState();
        state.Pass([]);

        var result = await CheckAsync(state);

        Assert.Equal(HealthStatus.Healthy, result.Status);
    }

    /// <summary>
    /// A validation that passed with warnings is degraded, and names them.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenPassedValidationWithWarningsWhenCheckingThenIsDegradedNamingThem()
    {
        var state = new JournalValidationState();
        state.Pass(["The role 'journal_writer' has UPDATE on journals.sales_order."]);

        var result = await CheckAsync(state);

        Assert.Equal(HealthStatus.Degraded, result.Status);
        Assert.Contains("UPDATE on journals.sales_order", result.Description, StringComparison.Ordinal);
    }

    /// <summary>
    /// A validation that failed is unhealthy, and names the problems.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenFailedValidationWhenCheckingThenIsUnhealthyNamingTheProblems()
    {
        var state = new JournalValidationState();
        state.Fail(["The journal table journals.sales_order doesn't exist."]);

        var result = await CheckAsync(state);

        Assert.Equal(HealthStatus.Unhealthy, result.Status);
        Assert.Contains("journals.sales_order doesn't exist", result.Description, StringComparison.Ordinal);
    }

    /// <summary>
    /// <c>AddEventJournal</c> registers the check once, however often it's called, as <c>cairn-journal</c>, tagged
    /// <c>startup</c> and <c>ready</c>, and it reports the silo's validation state.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenEventJournalAddedTwiceWhenListingHealthChecksThenHasTheJournalCheckOnce()
    {
        var silo = new ServiceSiloBuilder();
        silo.AddEventJournal(options => options.Source = "/sales/order-service");
        silo.AddEventJournal(options => options.Source = "/sales/order-service");
        await using var services = silo.Services.AddLogging().BuildServiceProvider();

        var registration = Assert.Single(services.GetRequiredService<IOptions<HealthCheckServiceOptions>>().Value.Registrations);
        services.GetRequiredService<JournalValidationState>().Pass([]);
        var report = await services.GetRequiredService<HealthCheckService>().CheckHealthAsync(TestContext.Current.CancellationToken);

        Assert.Equal("cairn-journal", registration.Name);
        Assert.Equal(["ready", "startup"], registration.Tags.Order(StringComparer.Ordinal));
        Assert.Equal(HealthStatus.Healthy, report.Entries["cairn-journal"].Status);
    }

    private static Task<HealthCheckResult> CheckAsync(JournalValidationState state)
    {
        var check = new JournalHealthCheck(state);
        var context = new HealthCheckContext
        {
            Registration = new HealthCheckRegistration("cairn-journal", check, failureStatus: null, tags: null),
        };
        return check.CheckHealthAsync(context, TestContext.Current.CancellationToken);
    }
}
