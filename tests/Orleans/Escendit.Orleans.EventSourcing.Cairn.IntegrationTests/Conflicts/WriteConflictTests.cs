// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Conflicts;

using Escendit.Orleans.EventSourcing.Cairn.Testing.Conflicts;
using global::Orleans.TestingHost;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

/// <summary>
/// Pins what Orleans' <c>CustomStorage</c> provider does when <c>ApplyUpdatesToStorage</c> reports a conflict
/// (issue #8), on a PostgreSQL table where a conflict is a unique-key violation. The unit tests run the same scenario
/// on an in-memory event log.
/// </summary>
/// <param name="postgres">The PostgreSQL server.</param>
public class WriteConflictTests(PostgreSqlContainerFixture postgres)
{
    /// <summary>
    /// Plain <c>RaiseEvent</c>: Orleans re-reads and resubmits the loser's same event, without running its command
    /// again, so the balance goes below zero.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenTwoWritersAtTheSameVersionWhenTheLoserRaisesUnconditionallyThenOrleansResubmitsTheSameEventWithoutRerunningTheCommand()
    {
        var outcome = await RunAsync("acct-unconditional", RaiseMode.Unconditional);

        AssertWriterAWon(outcome);
        var writerB = outcome.WriterB;
        Assert.Equal((5, 100), (writerB.Loaded.Version, writerB.Loaded.Balance));
        Assert.Equal(new WithdrawalResult(WithdrawalOutcome.Accepted, 1), writerB.Result);
        Assert.Equal(1, writerB.Report.CommandExecutions);
        Assert.Collection(
            writerB.Report.StorageCalls,
            call => AssertStorageCall(5, "b-1", false, call),
            call => AssertStorageCall(6, "b-1", true, call));
        Assert.Equal((7, -30), (writerB.Report.Version, writerB.Report.Balance));
        Assert.Equal(7, outcome.Stored.Count);
        Assert.Equal(new Withdrawn(80, "a-1"), outcome.Stored[5]);
        Assert.Equal(new Withdrawn(50, "b-1"), outcome.Stored[6]);
    }

    /// <summary>
    /// <c>RaiseConditionalEvent</c>: the raise returns <see langword="false"/> and Orleans drops the loser's event; the
    /// command reloads, runs again on the current balance, and rejects.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenTwoWritersAtTheSameVersionWhenTheLoserRaisesConditionallyThenTheRaiseReturnsFalseAndTheRerunRejects()
    {
        var outcome = await RunAsync("acct-conditional", RaiseMode.Conditional);

        AssertWriterAWon(outcome);
        var writerB = outcome.WriterB;
        Assert.Equal((5, 100), (writerB.Loaded.Version, writerB.Loaded.Balance));
        Assert.False(writerB.Report.FirstConditionalRaiseResult);
        Assert.Equal(new WithdrawalResult(WithdrawalOutcome.Rejected, 2), writerB.Result);
        Assert.Equal(2, writerB.Report.CommandExecutions);
        Assert.Collection(writerB.Report.StorageCalls, call => AssertStorageCall(5, "b-1", false, call));
        Assert.Equal((6, 20), (writerB.Report.Version, writerB.Report.Balance));
        Assert.Equal(6, outcome.Stored.Count);
        Assert.Equal(new Withdrawn(80, "a-1"), outcome.Stored[5]);
        Assert.DoesNotContain(outcome.Stored, @event => @event.EventId.StartsWith("b-", StringComparison.Ordinal));
    }

    private static void AssertWriterAWon(WriteConflictOutcome outcome)
    {
        var writerA = outcome.WriterA;
        Assert.Equal((5, 100), (writerA.Loaded.Version, writerA.Loaded.Balance));
        Assert.Equal(WithdrawalOutcome.Accepted, writerA.Result.Outcome);
        Assert.Collection(writerA.Report.StorageCalls, call => AssertStorageCall(5, "a-1", true, call));
        Assert.Equal((6, 20), (writerA.Report.Version, writerA.Report.Balance));
    }

    private static void AssertStorageCall(int expectedVersion, string eventId, bool result, StorageCall call)
    {
        Assert.Equal(expectedVersion, call.ExpectedVersion);
        Assert.Equal([eventId], call.EventIds);
        Assert.Equal(result, call.Result);
    }

    private async Task<WriteConflictOutcome> RunAsync(string aggregateId, RaiseMode mode)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var dataSource = postgres.CreateDataSource();
        var log = new PostgreSqlConflictProbeLog(dataSource);
        await log.CreateTableAsync(cancellationToken);
        var builder = new InProcessTestClusterBuilder(1);
        builder.ConfigureSilo((_, silo) =>
        {
            silo.AddCustomStorageBasedLogConsistencyProvider(ConflictProbeGrain.ProviderName);
            silo.Services.AddSingleton<IConflictProbeLog>(log);
        });
        await using var cluster = builder.Build();
        await cluster.DeployAsync(cancellationToken);

        return await WriteConflictScenario.RunAsync(cluster.Client, log, aggregateId, mode, cancellationToken);
    }
}
