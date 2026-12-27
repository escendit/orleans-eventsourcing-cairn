// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Aggregates;

using Escendit.Orleans.EventSourcing.Cairn.Testing.Fakes;
using Escendit.Orleans.EventSourcing.Cairn.Testing.Stamps;
using global::Orleans.Runtime;
using Xunit;

/// <summary>
/// Tests that a state sees each event's metadata in its envelope, through the <c>Apply</c> the Cairn source generator
/// writes, and sees the same metadata when the aggregate is read back: from the journal, from a snapshot and the events
/// after it, and from <c>LogStorage</c>'s log.
/// </summary>
public class StampedOrderTests(PostgreSqlContainerFixture postgres)
{
    private const string TraceParent = "00-0af7651916cd43dd8448eb211c80319c-b7ad6b7169203331-01";

    private static readonly Guid Correlation = Guid.Parse("01940000-0000-7000-9000-000000000001");

    private static readonly Guid Causation = Guid.Parse("01940000-0000-7000-a000-000000000001");

    /// <summary>
    /// Gets every provider, with a call that sets every optional value of the context, and one that sets none.
    /// </summary>
    /// <value>The providers, and whether the call sets the optional values.</value>
    public static TheoryData<JournalProvider, bool> Cases { get; } = new()
    {
        { JournalProvider.CustomStorage, true },
        { JournalProvider.CustomStorage, false },
        { JournalProvider.CustomStorageWithSnapshots, true },
        { JournalProvider.CustomStorageWithSnapshots, false },
        { JournalProvider.LogStorage, true },
        { JournalProvider.LogStorage, false },
    };

    /// <summary>
    /// When the events are raised, the state records the metadata Execute created for each: its id, the organization,
    /// the source, the times, the actor, and the call's correlation, causation, and trace context, through each form
    /// of <c>Apply</c>.
    /// </summary>
    /// <param name="provider">The log-consistency provider.</param>
    /// <param name="full">Whether the call sets the optional values of the context.</param>
    /// <returns>A task that completes when the test has run.</returns>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task GivenCommandsWhenTheyAreRaisedThenTheStateRecordsTheirMetadata(JournalProvider provider, bool full)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var silo = await StampedOrderSilo.StartAsync(postgres, provider, Database("raised", provider, full), cancellationToken);
        var order = silo.Order("org-01/order-0001");

        var state = await RunAsync(order, full, cancellationToken);

        Assert.Equal(Expected(1, full), state.Placed);
        Assert.Equal(["gift"], state.Notes);
        Assert.Equal(new Dictionary<string, int> { ["sku-2"] = 1 }, state.Lines);
        Assert.Equal([Expected(3, full), Expected(4, full), Expected(5, full)], state.LineStamps);
    }

    /// <summary>
    /// After a deactivation, the state read back is the state the events were raised into: every metadata value the
    /// state saw when they were raised, it sees again.
    /// </summary>
    /// <param name="provider">The log-consistency provider.</param>
    /// <param name="full">Whether the call sets the optional values of the context.</param>
    /// <returns>A task that completes when the test has run.</returns>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task GivenRaisedEventsWhenTheGrainIsReadBackThenTheStateSeesTheSameMetadata(JournalProvider provider, bool full)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var silo = await StampedOrderSilo.StartAsync(postgres, provider, Database("read", provider, full), cancellationToken);
        var order = silo.Order("org-01/order-0001");
        var raised = await RunAsync(order, full, cancellationToken);

        await order.Deactivate(cancellationToken);
        var read = await order.GetView(cancellationToken);

        Assert.Equal(raised.Placed, read.Placed);
        Assert.Equal(raised.Amount, read.Amount);
        Assert.Equal(raised.Notes, read.Notes);
        Assert.Equal(raised.Lines, read.Lines);
        Assert.Equal(raised.LineStamps, read.LineStamps);
    }

    private static string Database(string test, JournalProvider provider, bool full) =>
        $"stamps_{test}_{provider switch
        {
            JournalProvider.CustomStorage => "custom",
            JournalProvider.CustomStorageWithSnapshots => "snapshots",
            _ => "log",
        }}_{(full ? "full" : "bare")}";

    // Five events: the order placed, a note, two lines added, and one removed. With snapshots every two events, the
    // aggregate is read back from the snapshot at version 4 and the event after it.
    private static async Task<StampedOrderState> RunAsync(IStampedOrderGrain order, bool full, CancellationToken cancellationToken)
    {
        try
        {
            JournalRequestContext.SetActor("app_user", "user-01");
            if (full)
            {
                JournalRequestContext.SetSource("/sales/import");
                RequestContext.Set(JournalRequestContext.CorrelationId, Correlation);
                RequestContext.Set(JournalRequestContext.CausationId, Causation);
                RequestContext.Set(JournalRequestContext.TraceParent, TraceParent);
                RequestContext.Set(JournalRequestContext.TraceState, string.Empty);
            }

            await order.Place(80.00m, cancellationToken);
            await order.Note("gift", cancellationToken);
            await order.AddLine("sku-1", 2, cancellationToken);
            await order.RemoveLine("sku-1", cancellationToken);
            await order.AddLine("sku-2", 1, cancellationToken);
            return await order.GetView(cancellationToken);
        }
        finally
        {
            RequestContext.Clear();
        }
    }

    // The metadata of the event raised as the given number, by the call RunAsync makes.
    private static Stamp Expected(int number, bool full) =>
        new(
            SequentialJournalEventIdGenerator.Id(number),
            "org-01",
            full ? "/sales/import" : AggregateSilo.Source,
            AggregateSilo.StoredNow,
            AggregateSilo.StoredNow,
            "app_user",
            "user-01",
            full ? Correlation : null,
            full ? Causation : null,
            full ? TraceParent : null,
            full ? string.Empty : null);
}
