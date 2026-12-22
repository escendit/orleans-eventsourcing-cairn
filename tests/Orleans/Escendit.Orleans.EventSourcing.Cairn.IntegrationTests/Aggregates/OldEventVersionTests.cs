// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Aggregates;

using System.Text;
using Escendit.Orleans.EventSourcing.Cairn.Testing.Fixtures;
using Escendit.Orleans.EventSourcing.Cairn.Testing.Sales;
using Xunit;

/// <summary>
/// Tests a journal aggregate on streams that older code wrote: the committed event fixtures, seeded as rows in SQL,
/// past the journal store. The aggregate activates on them, upcast; a new command appends the current major; and the
/// old rows stay byte for byte as they were. <c>CustomStorage</c> only: under <c>LogStorage</c>, the journal isn't
/// read.
/// </summary>
/// <param name="postgres">The PostgreSQL server.</param>
public class OldEventVersionTests(PostgreSqlContainerFixture postgres)
{
    // The stream of the older major: placed.v1, then line-added.v1.
    private const string OlderMajor = "order-0001";

    /// <summary>
    /// Gets every stream the fixtures record, with the placed order's snapshot it activates to, field by field so
    /// each row stays serializable: an older major (<c>placed.v1</c>, upcast to
    /// <see cref="SalesOrderUpcasters.DefaultCurrency"/>), an older minor (<c>placed.v2.0</c>), and the current version
    /// (<c>placed.v2.1</c>).
    /// </summary>
    /// <value>The aggregate ids, in <c>org-01</c>, with their version, amount, currency, and quantity.</value>
    public static TheoryData<string, int, decimal, string, int> Streams { get; } = new()
    {
        { OlderMajor, 2, 120.50m, SalesOrderUpcasters.DefaultCurrency, 3 },
        { "order-0002", 1, 80.00m, "CHF", 0 },
        { "order-0003", 1, 42.10m, "USD", 0 },
    };

    /// <summary>
    /// Gets the aggregate id of every stream the fixtures record.
    /// </summary>
    /// <value>The aggregate ids, in <c>org-01</c>.</value>
    public static TheoryData<string> AggregateIds { get; } = [OlderMajor, "order-0002", "order-0003"];

    /// <summary>
    /// The aggregate activates on a stream's fixture rows to the state they record, through the upcasters where
    /// they're of an older major.
    /// </summary>
    /// <param name="aggregateId">The stream's aggregate id.</param>
    /// <param name="version">The version it activates to.</param>
    /// <param name="amount">The amount it activates to.</param>
    /// <param name="currency">The currency it activates to.</param>
    /// <param name="quantity">The total quantity of its lines.</param>
    /// <returns>A task that completes when the test has run.</returns>
    [Theory]
    [MemberData(nameof(Streams))]
    public async Task GivenEveryFixtureStreamWhenActivatingThenTheStateMatches(
        string aggregateId,
        int version,
        decimal amount,
        string currency,
        int quantity)
    {
        ArgumentException.ThrowIfNullOrEmpty(aggregateId);
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var silo = await SeededSiloAsync("activate", aggregateId, cancellationToken);

        var snapshot = await silo.Order($"org-01/{aggregateId}").GetSnapshot(cancellationToken);

        Assert.Equal(new SalesOrderSnapshot(version, true, amount, currency, quantity), snapshot);
    }

    /// <summary>
    /// After a command on a stream that older code wrote, its rows are what they were, byte for byte: every column,
    /// <c>position</c> and <c>recorded_at</c> included, and <c>data</c> the fixture's text. The command added one row.
    /// </summary>
    /// <param name="aggregateId">The stream's aggregate id.</param>
    /// <returns>A task that completes when the test has run.</returns>
    [Theory]
    [MemberData(nameof(AggregateIds))]
    public async Task GivenRowsOfAnOlderVersionWhenACommandRunsThenTheOldRowsAreUnchangedByteForByte(
        string aggregateId)
    {
        ArgumentException.ThrowIfNullOrEmpty(aggregateId);
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var silo = await SeededSiloAsync("bytes", aggregateId, cancellationToken);
        var seeded = await JournalRows.ReadAsync(silo.Database, "org-01", aggregateId, cancellationToken);
        JournalRequestContext.SetActor("app_user", "user-01");

        await silo.Order($"org-01/{aggregateId}").AddLine("sku-9", 4, cancellationToken);

        var after = await JournalRows.ReadAsync(silo.Database, "org-01", aggregateId, cancellationToken);
        Assert.Equal(Fixtures(aggregateId).Count(), seeded.Count);
        Assert.Equal(seeded.Count + 1, after.Count);
        Assert.Equal(seeded, after.Take(seeded.Count));
        Assert.Equal(
            Fixtures(aggregateId).Select(fixture => Encoding.UTF8.GetString(fixture.Recorded.Event.Data!.Value.Span)),
            after.Take(seeded.Count).Select(row => row.Data));
    }

    /// <summary>
    /// A command on a stream of an older major appends an event of the current major after the old rows. The upcast
    /// event isn't stored: the old row keeps its older type.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenRowsOfAnOlderMajorWhenACommandRunsThenItAppendsTheCurrentMajor()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var silo = await SeededSiloAsync("append", OlderMajor, cancellationToken);
        JournalRequestContext.SetActor("app_user", "user-01");

        await silo.Order($"org-01/{OlderMajor}").AddLine("sku-9", 4, cancellationToken);

        var stored = await silo.ReadAsync(OlderMajor, cancellationToken);
        Assert.Equal(
            [
                (1, "com.example.sales.order.placed.v1", "https://example.com/schemas/sales/order/placed/v1.0.json"),
                (2, SalesOrderRegistration.LineAddedType, SalesOrderRegistration.LineAddedSchema),
                (3, SalesOrderRegistration.LineAddedType, SalesOrderRegistration.LineAddedSchema),
            ],
            stored.Select(recorded => (recorded.Version, recorded.Event.Type, recorded.Event.DataSchema)));
        Assert.Equal("""{"sku":"sku-9","quantity":4}""", Encoding.UTF8.GetString(stored[2].Event.Data!.Value.Span));
    }

    /// <summary>
    /// After a command on a stream of an older major, the aggregate activates again on the old rows and the new one.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenRowsOfAnOlderMajorWhenTheGrainIsReactivatedThenItReplaysOldAndNewRows()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var silo = await SeededSiloAsync("replay", OlderMajor, cancellationToken);
        var order = silo.Order($"org-01/{OlderMajor}");
        JournalRequestContext.SetActor("app_user", "user-01");
        await order.AddLine("sku-9", 4, cancellationToken);

        await order.Deactivate(cancellationToken);
        var snapshot = await order.GetSnapshot(cancellationToken);

        Assert.Equal(new SalesOrderSnapshot(3, true, 120.50m, SalesOrderUpcasters.DefaultCurrency, 7), snapshot);
    }

    private static IEnumerable<EventFixture> Fixtures(string aggregateId) =>
        EventFixture.LoadAll(SalesOrderRegistration.AggregateType)
            .Where(fixture => fixture.Stream.AggregateId == aggregateId);

    // A CustomStorage silo on a database of the test's own, with the stream's fixture rows, before any activation.
    private async Task<AggregateSilo> SeededSiloAsync(string test, string aggregateId, CancellationToken cancellationToken)
    {
        var silo = await AggregateSilo.StartAsync(
            postgres,
            JournalProvider.CustomStorage,
            $"old_{test}_{aggregateId.Replace('-', '_')}",
            cancellationToken);
        try
        {
            await JournalRows.SeedAsync(silo.Database, Fixtures(aggregateId), cancellationToken);
            return silo;
        }
        catch
        {
            await silo.DisposeAsync();
            throw;
        }
    }
}
