// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Relay.Contract;

using Escendit.Orleans.EventSourcing.Cairn.Relay.Strategies;
using Xunit;

/// <summary>
/// The contract every relay strategy keeps (ADR 0007), run against each strategy by a class that derives from this
/// one: it never skips an event, even one that commits after a later one; it keeps each stream in version order; it
/// only moves forward when it acknowledges; it lets one instance hold a partition; it resumes from its last
/// acknowledgement; and it keeps the ordering it declares.
/// </summary>
public abstract class JournalRelayStrategyContractTests
{
    private const string Relay = "orders-to-streams";

    /// <summary>
    /// Gets the ordering the strategy under test declares.
    /// </summary>
    /// <value>The ordering.</value>
    protected abstract RelayOrdering ExpectedOrdering { get; }

    /// <summary>
    /// The strategy declares the ordering it's tested for.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenStrategyWhenReadingItsOrderingThenItIsTheOneTested()
    {
        await using var journal = await CreateJournalAsync("contract_ordering", TestContext.Current.CancellationToken);

        Assert.Equal(ExpectedOrdering, journal.CreateStrategy(Relay).Ordering);
    }

    /// <summary>
    /// An append that took its <c>position</c> first but commits after a later one is never skipped: nothing behind it
    /// is read while it's open, and both are read once it commits.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenAppendsCommittingOutOfPositionOrderWhenRelayingThenNoneIsSkipped()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journal = await CreateJournalAsync("contract_commit_order", cancellationToken);
        await using var claim = await ClaimAsync(journal.CreateStrategy(Relay), cancellationToken);
        await using var reader = new ClaimReader(journal, claim, cancellationToken);
        await using (var early = await journal.BeginAppendAsync("order-01", 1, 1, cancellationToken))
        {
            await journal.AppendAsync("sales.order", "order-02", 1, 2, cancellationToken);
            Assert.True(await reader.FindsNothingAsync());

            await early.CommitAsync(cancellationToken);
        }

        var batches = await reader.ReadEventsAsync(2);

        Assert.Equal([1, 2], batches.SelectMany(batch => batch.Events).Select(journal.NumberOf).Order());
    }

    /// <summary>
    /// Writers that race to append to the same streams, through the journal's append path, are relayed with every
    /// stream in version order, and none missing.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenRacingAppendsToOneStreamWhenRelayingThenEachStreamIsInVersionOrder()
    {
        const int Writers = 4;
        const int EventsPerStream = 12;
        string[] streams = ["order-01", "order-02"];
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journal = await CreateJournalAsync("contract_stream_order", cancellationToken);
        var next = 0;

        // Each writer appends the next version of a stream, and tries again on a conflict, as a grain would.
        await Task.WhenAll(Enumerable.Range(0, Writers).Select(_ => Task.Run(
            async () =>
            {
                foreach (var stream in streams)
                {
                    while (true)
                    {
                        var version = await journal.NextVersionAsync(stream, cancellationToken);
                        if (version > EventsPerStream)
                        {
                            break;
                        }

                        try
                        {
                            await journal.AppendAsync("sales.order", stream, version, Interlocked.Increment(ref next), cancellationToken);
                        }
                        catch (InvalidOperationException)
                        {
                            // Another writer took the version.
                        }
                    }
                }
            },
            cancellationToken)));
        await using var claim = await ClaimAsync(journal.CreateStrategy(Relay), cancellationToken);
        await using var reader = new ClaimReader(journal, claim, cancellationToken);

        var relayed = (await reader.ReadEventsAsync(EventsPerStream * streams.Length)).SelectMany(batch => batch.Events).ToList();

        foreach (var stream in streams)
        {
            Assert.Equal(
                Enumerable.Range(1, EventsPerStream),
                relayed.Where(relayedEvent => relayedEvent.Subject == stream).Select(relayedEvent => relayedEvent.AggregateVersion));
        }
    }

    /// <summary>
    /// An acknowledgement only moves forward: acknowledging an earlier batch after a later one leaves the later one's
    /// position, so the next claim reads only what comes after it.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenEarlierBatchAcknowledgedLastWhenClaimingAgainThenResumesAfterTheLaterOne()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journal = await CreateJournalAsync("contract_ack_forward", cancellationToken);
        for (var version = 1; version <= 4; version++)
        {
            await journal.AppendAsync("sales.order", "order-01", version, version, cancellationToken);
        }

        await using (var claim = await ClaimAsync(journal.CreateStrategy(Relay), cancellationToken))
        await using (var reader = new ClaimReader(journal, claim, cancellationToken))
        {
            var batches = await reader.ReadEventsAsync(4);
            await claim.AcknowledgeAsync(batches[^1], cancellationToken);
            await claim.AcknowledgeAsync(batches[0], cancellationToken);
        }

        await journal.AppendAsync("sales.order", "order-01", 5, 5, cancellationToken);
        await using var resumed = await ClaimAsync(journal.CreateStrategy(Relay), cancellationToken);
        await using var resumedReader = new ClaimReader(journal, resumed, cancellationToken);

        Assert.Equal([5], (await resumedReader.NextAsync()).Events.Select(journal.NumberOf));
    }

    /// <summary>
    /// After a restart, a relay reads from its last acknowledgement: nothing acknowledged is read again, and nothing
    /// after it is lost, including what was appended while it was down.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenAcknowledgedBatchWhenRestartingThenResumesWithoutLoss()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journal = await CreateJournalAsync("contract_restart", cancellationToken);
        for (var version = 1; version <= 3; version++)
        {
            await journal.AppendAsync("sales.order", "order-01", version, version, cancellationToken);
        }

        await using (var claim = await ClaimAsync(journal.CreateStrategy(Relay), cancellationToken))
        await using (var reader = new ClaimReader(journal, claim, cancellationToken))
        {
            await claim.AcknowledgeAsync(await reader.NextAsync(), cancellationToken);
        }

        await journal.AppendAsync("sales.order", "order-01", 4, 4, cancellationToken);
        await using var restarted = await ClaimAsync(journal.CreateStrategy(Relay), cancellationToken);
        await using var restartedReader = new ClaimReader(journal, restarted, cancellationToken);

        var relayed = (await restartedReader.ReadEventsAsync(2)).SelectMany(batch => batch.Events).Select(journal.NumberOf);

        Assert.Equal([3, 4], relayed);
    }

    /// <summary>
    /// Only one instance holds a partition: a second can't claim it until the first lets it go.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenClaimedPartitionWhenAnotherInstanceTriesThenItCantUntilReleased()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journal = await CreateJournalAsync("contract_one_claim", cancellationToken);
        var first = journal.CreateStrategy(Relay);
        var second = journal.CreateStrategy(Relay);
        var partition = Assert.Single(await first.GetPartitionsAsync(Relay, cancellationToken), p => p.Name == "sales.order");

        var held = await first.TryClaimAsync(Relay, partition, cancellationToken);
        Assert.NotNull(held);
        Assert.Null(await second.TryClaimAsync(Relay, partition, cancellationToken));
        await held.DisposeAsync();

        await using var taken = await second.TryClaimAsync(Relay, partition, cancellationToken);
        Assert.NotNull(taken);
    }

    /// <summary>
    /// Another relay name has its own claims: two relays, such as to two brokers, each hold the partition.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenTwoRelaysWhenClaimingThePartitionThenEachHoldsItsOwn()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journal = await CreateJournalAsync("contract_two_relays", cancellationToken);
        var partition = new RelayPartition("sales.order");

        await using var first = await journal.CreateStrategy(Relay).TryClaimAsync(Relay, partition, cancellationToken);
        await using var second = await journal.CreateStrategy("orders-to-archive").TryClaimAsync("orders-to-archive", partition, cancellationToken);

        Assert.NotNull(first);
        Assert.NotNull(second);
    }

    /// <summary>
    /// A claim that's lost, as with its connection, says so, and the partition can be claimed by another instance.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenLostClaimWhenItNoticesThenItSignalsLostAndAnotherInstanceCanClaim()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journal = await CreateJournalAsync("contract_lost_claim", cancellationToken);
        var partition = new RelayPartition("sales.order");
        await using var lost = await ClaimAsync(journal.CreateStrategy(Relay), cancellationToken);
        var signalled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var registration = lost.Lost.Register(() => signalled.TrySetResult());

        await journal.LoseClaimsAsync(cancellationToken);
        await journal.LetClaimsNoticeAsync(cancellationToken);
        await signalled.Task.WaitAsync(cancellationToken);

        await using var taken = await journal.CreateStrategy(Relay).TryClaimAsync(Relay, partition, cancellationToken);
        Assert.NotNull(taken);
    }

    /// <summary>
    /// The strategy keeps the ordering it declares: one stable order within each partition, so two relays that read
    /// the same partition from its start read it in the same order.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenOneJournalWhenTwoRelaysReadAPartitionThenTheyReadTheSameOrder()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journal = await CreateJournalAsync("contract_same_order", cancellationToken);
        var number = 0;
        for (var version = 1; version <= 3; version++)
        {
            foreach (var stream in new[] { "order-02", "order-01", "order-03" })
            {
                await journal.AppendAsync("sales.order", stream, version, ++number, cancellationToken);
            }
        }

        List<List<int>> orders = [];
        foreach (var relay in new[] { Relay, "orders-to-archive" })
        {
            await using var claim = await ClaimAsync(journal.CreateStrategy(relay), cancellationToken, relay);
            await using var reader = new ClaimReader(journal, claim, cancellationToken);
            orders.Add([.. (await reader.ReadEventsAsync(number)).SelectMany(batch => batch.Events).Select(journal.NumberOf)]);
        }

        Assert.Equal(orders[0], orders[1]);
        Assert.Equal(number, orders[0].Distinct().Count());
    }

    /// <summary>
    /// Each relayed event is the stored row, as stored: every attribute, the data byte for byte, and the extensions.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenStoredEventWhenRelayingThenItIsTheRowAsStored()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journal = await CreateJournalAsync("contract_as_stored", cancellationToken);
        await journal.AppendAsync("sales.order", "order-01", 1, 7, cancellationToken);
        await using var claim = await ClaimAsync(journal.CreateStrategy(Relay), cancellationToken);
        await using var reader = new ClaimReader(journal, claim, cancellationToken);

        var relayed = Assert.Single((await reader.NextAsync()).Events);

        AssertStoredEvent(relayed, 7);
        Assert.Equal("1.0", relayed.SpecVersion);
        Assert.Equal("order-01", relayed.Subject);
        Assert.Equal("org-01", relayed.Organization);
        Assert.Equal("sales.order", relayed.AggregateType);
        Assert.Equal(1, relayed.AggregateVersion);
    }

    /// <summary>
    /// Creates the journal the test runs on, in a database of its own.
    /// </summary>
    /// <param name="name">A name unique to the test.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The journal.</returns>
    protected abstract Task<IRelayContractJournal> CreateJournalAsync(string name, CancellationToken cancellationToken);

    /// <summary>
    /// Checks that a relayed event carries every stored attribute of the event the journal appended with a number.
    /// </summary>
    /// <param name="relayed">The relayed event.</param>
    /// <param name="number">The appended event's number.</param>
    protected abstract void AssertStoredEvent(Cairn.Relay.RelayedEvent relayed, int number);

    private static async Task<IRelayClaim> ClaimAsync(
        IJournalRelayStrategy strategy,
        CancellationToken cancellationToken,
        string relay = Relay)
    {
        var claim = await strategy.TryClaimAsync(relay, new RelayPartition("sales.order"), cancellationToken);
        Assert.NotNull(claim);
        return claim;
    }
}
