// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Aggregates;

using Escendit.Orleans.EventSourcing.Cairn.Testing.Sales;
using Xunit;

/// <summary>
/// Tests that the same grain, with the same commands, behaves the same under <c>LogStorage</c> and under
/// <c>CustomStorage</c> on PostgreSQL: every command's outcome, version, and state, across deactivation and replay.
/// </summary>
/// <remarks>
/// A command that loses a conflict is tested under <c>CustomStorage</c> only, in <see cref="JournaledAggregateTests"/>:
/// under <c>LogStorage</c> on memory storage in one silo, there's no second writer to lose to.
/// </remarks>
/// <param name="postgres">The PostgreSQL server.</param>
public class ProviderParityTests(PostgreSqlContainerFixture postgres)
{
    private static readonly SalesOrderSnapshot New = new(0, false, 0m, null, 0);

    private static readonly SalesOrderSnapshot Placed = new(1, true, 80.00m, "CHF", 0);

    private static readonly SalesOrderSnapshot TwoLines = new(3, true, 80.00m, "CHF", 5);

    private static readonly SalesOrderSnapshot ThreeLines = new(4, true, 80.00m, "CHF", 6);

    /// <summary>
    /// Gets both providers.
    /// </summary>
    /// <value>The providers.</value>
    public static TheoryData<JournalProvider> Providers { get; } =
        [JournalProvider.CustomStorage, JournalProvider.LogStorage];

    /// <summary>
    /// Under either provider, every step of the script has the outcome and the state the order's rules give it.
    /// </summary>
    /// <param name="provider">The provider.</param>
    /// <returns>A task that completes when the test has run.</returns>
    [Theory]
    [MemberData(nameof(Providers))]
    public async Task GivenTheCommandScriptWhenRunUnderAProviderThenEveryStepHasTheExpectedOutcomeAndState(
        JournalProvider provider)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var silo = await AggregateSilo.StartAsync(postgres, provider, Database("script", provider), cancellationToken);

        var steps = await SalesOrderScenario.RunAsync(silo.Order("org-01/order-script"), cancellationToken);

        Assert.Equal(
            [
                Accepted("GetSnapshot()", New),
                Rejected("AddLine(sku-1, 1)", SalesOrderGrain.NotPlaced, New),
                Accepted("Place(80.00, CHF)", Placed),
                Rejected("Place(90.00, EUR)", SalesOrderGrain.AlreadyPlaced, Placed),
                Accepted("AddLine(sku-1, 2)", new SalesOrderSnapshot(2, true, 80.00m, "CHF", 2)),
                Accepted("AddLine(sku-2, 3)", TwoLines),
                Accepted("Deactivate()", TwoLines),
                Accepted("AddLine(sku-3, 1)", ThreeLines),
                Accepted("Deactivate()", ThreeLines),
            ],
            steps);
    }

    /// <summary>
    /// The script's steps under <c>CustomStorage</c> are the steps under <c>LogStorage</c>, one for one.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenTheCommandScriptWhenRunUnderBothProvidersThenTheStepsAreTheSame()
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        var custom = await RunAsync(JournalProvider.CustomStorage, cancellationToken);
        var log = await RunAsync(JournalProvider.LogStorage, cancellationToken);

        Assert.Equal(log, custom);
    }

    private static string Database(string test, JournalProvider provider) =>
        $"parity_{test}_{(provider == JournalProvider.CustomStorage ? "custom" : "log")}";

    private static SalesOrderStep Accepted(string call, SalesOrderSnapshot snapshot) =>
        new(call, SalesOrderStepOutcome.Accepted, null, snapshot);

    private static SalesOrderStep Rejected(string call, string rejection, SalesOrderSnapshot snapshot) =>
        new(call, SalesOrderStepOutcome.Rejected, rejection, snapshot);

    private async Task<IReadOnlyList<SalesOrderStep>> RunAsync(JournalProvider provider, CancellationToken cancellationToken)
    {
        await using var silo = await AggregateSilo.StartAsync(postgres, provider, Database("both", provider), cancellationToken);
        return await SalesOrderScenario.RunAsync(silo.Order("org-01/order-both"), cancellationToken);
    }
}
