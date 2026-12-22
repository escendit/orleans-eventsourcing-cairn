// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Benchmarks.Infrastructure;

using Escendit.Orleans.EventSourcing.Cairn.Benchmarks.Ledger;
using Escendit.Orleans.EventSourcing.Cairn.PostgreSQL;
using global::Orleans;
using global::Orleans.Hosting;
using global::Orleans.Runtime;
using global::Orleans.TestingHost;
using Microsoft.Extensions.DependencyInjection;

/// <summary>
/// A one-silo cluster that runs the <c>bench.ledger</c> aggregate under <c>CustomStorage</c>, on the benchmark
/// journal, with the default clock and event ids, as an application runs it.
/// </summary>
public sealed class LedgerSilo : IAsyncDisposable
{
    /// <summary>
    /// The CloudEvent source the silo's events are stored with.
    /// </summary>
    public const string Source = "/bench/ledger-service";

    /// <summary>
    /// The organization of every benchmark stream.
    /// </summary>
    public const string Organization = "org-01";

    private LedgerSilo(InProcessTestCluster cluster)
    {
        Cluster = cluster;
    }

    /// <summary>
    /// Gets the cluster.
    /// </summary>
    /// <value>The cluster.</value>
    public InProcessTestCluster Cluster { get; }

    /// <summary>
    /// Starts a silo on a journal.
    /// </summary>
    /// <param name="journal">The journal.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The silo, started.</returns>
    public static async Task<LedgerSilo> StartAsync(BenchmarkJournal journal, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(journal);
        var builder = new InProcessTestClusterBuilder(1);
        builder.ConfigureSilo((_, silo) =>
        {
            silo.AddCustomStorageBasedLogConsistencyProvider(LedgerGrain.ProviderName);
            silo.Services
                .AddSingleton(journal.SiloDataSource)
                .AddCairnPostgreSqlJournal()
                .AddJournalAggregate<LedgerGrain>(LedgerRegistration.Configure);
            silo.AddEventJournal(options => options.Source = Source);
        });
        var cluster = builder.Build();
        await cluster.DeployAsync(cancellationToken);
        return new LedgerSilo(cluster);
    }

    /// <summary>
    /// Gets a ledger grain in <see cref="Organization"/>.
    /// </summary>
    /// <param name="aggregateId">The aggregate id.</param>
    /// <returns>The grain.</returns>
    public ILedgerGrain Ledger(string aggregateId) =>
        Cluster.Client.GetGrain<ILedgerGrain>($"{Organization}/{aggregateId}");

    /// <summary>
    /// Deactivates a ledger grain, and waits until the silo holds no activation of it, so the next call activates it
    /// again and reads its journal.
    /// </summary>
    /// <param name="aggregateId">The aggregate id.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that completes when the grain is deactivated.</returns>
    public async Task DeactivateAsync(string aggregateId, CancellationToken cancellationToken)
    {
        var grain = Ledger(aggregateId);
        await grain.Deactivate(cancellationToken);
        var management = Cluster.Client.GetGrain<IManagementGrain>(0);
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (await management.GetActivationAddress(grain, cancellationToken) is not null)
        {
            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException($"The grain {grain.GetGrainId()} is still active after 30 seconds.");
            }

            await Task.Delay(TimeSpan.FromMilliseconds(1), cancellationToken);
        }
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync() => Cluster.DisposeAsync();
}
