// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.PostgreSQL;

using System.Text;
using Escendit.Orleans.EventSourcing.Cairn.Journal;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;
using static Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.PostgreSQL.JournalStoreDatabase;

/// <summary>
/// Tests the PostgreSQL journal store on PostgreSQL: appends, conflicts, reads, and what round-trips. Each test has
/// a database of its own.
/// </summary>
/// <param name="postgres">The PostgreSQL server.</param>
public class PostgreSqlJournalStoreTests(PostgreSqlContainerFixture postgres)
{
    private static readonly JournalStreamId Order = new("sales.order", "org-01", "order-01");

    /// <summary>
    /// Gets <c>data</c> that a JSON parser would change: whitespace, key order, duplicate keys, escapes, raw
    /// non-ASCII text, and numbers beyond a double.
    /// </summary>
    /// <value>The data, as UTF-8 text.</value>
    public static TheoryData<string> AwkwardData { get; } =
    [
        "{ \"b\":1,  \"a\":2 }",
        "{\"a\":1,\"a\":2}",
        "\"\\u00e9 \\u0000 \\ud83d\\ude00\"",
        "\"é 😀\"",
        "12345678901234567890.12345678901234567890e-5",
        "[\n\t1 ,\r\n  2\n]",
        "null",
    ];

    /// <summary>
    /// A new aggregate's first append succeeds, and the read returns its events from version 1, as appended.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenEmptyStreamWhenAppendingThenReturnsTrueAndReadsEventsInVersionOrder()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MigrateAsync(postgres, "store_append", cancellationToken);
        await using var services = CreateServices(database.DataSource);
        var store = services.GetRequiredService<IJournalStore>();
        JournalEvent[] events = [CreateEvent(1), CreateEvent(2), CreateEvent(3)];

        var appended = await store.AppendAsync(Order, 0, events, cancellationToken);
        var read = await store.ReadAsync(Order, cancellationToken).ToListAsync(cancellationToken);

        Assert.True(appended);
        Assert.Equal([1, 2, 3], read.Select(recorded => recorded.Version));
        for (var i = 0; i < events.Length; i++)
        {
            AssertSameEvent(events[i], read[i].Event);
        }
    }

    /// <summary>
    /// Appends that each start at the stream's version continue it without gaps.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenTwoAppendsWhenReadingThenVersionsRunOnFromOne()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MigrateAsync(postgres, "store_two_appends", cancellationToken);
        await using var services = CreateServices(database.DataSource);
        var store = services.GetRequiredService<IJournalStore>();

        Assert.True(await store.AppendAsync(Order, 0, [CreateEvent(1), CreateEvent(2)], cancellationToken));
        Assert.True(await store.AppendAsync(Order, 2, [CreateEvent(3)], cancellationToken));
        var read = await store.ReadAsync(Order, cancellationToken).ToListAsync(cancellationToken);

        Assert.Equal([1, 2, 3], read.Select(recorded => recorded.Version));
        Assert.Equal([CreateEvent(1).Id, CreateEvent(2).Id, CreateEvent(3).Id], read.Select(recorded => recorded.Event.Id));
    }

    /// <summary>
    /// An append at a version another writer already took is a conflict: <see langword="false"/>, and nothing of it
    /// is stored.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenStaleExpectedVersionWhenAppendingThenReturnsFalseAndStoresNothing()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MigrateAsync(postgres, "store_stale_version", cancellationToken);
        await using var services = CreateServices(database.DataSource);
        var store = services.GetRequiredService<IJournalStore>();
        await store.AppendAsync(Order, 0, [CreateEvent(1)], cancellationToken);

        var appended = await store.AppendAsync(Order, 0, [CreateEvent(2), CreateEvent(3)], cancellationToken);
        var read = await store.ReadAsync(Order, cancellationToken).ToListAsync(cancellationToken);

        Assert.False(appended);
        Assert.Equal([CreateEvent(1).Id], read.Select(recorded => recorded.Event.Id));
    }

    /// <summary>
    /// An append from a version the stream hasn't reached, such as after the organization was erased, is a conflict
    /// too, so no stream ever has a gap.
    /// </summary>
    /// <param name="expectedVersion">The expected version, ahead of the stream's version 1.</param>
    /// <returns>A task that completes when the test has run.</returns>
    [Theory]
    [InlineData(2)]
    [InlineData(5)]
    public async Task GivenExpectedVersionAheadOfStreamWhenAppendingThenReturnsFalseAndStoresNothing(int expectedVersion)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MigrateAsync(postgres, $"store_ahead_{expectedVersion}", cancellationToken);
        await using var services = CreateServices(database.DataSource);
        var store = services.GetRequiredService<IJournalStore>();
        await store.AppendAsync(Order, 0, [CreateEvent(1)], cancellationToken);

        var appended = await store.AppendAsync(Order, expectedVersion, [CreateEvent(2), CreateEvent(3)], cancellationToken);
        var read = await store.ReadAsync(Order, cancellationToken).ToListAsync(cancellationToken);

        Assert.False(appended);
        Assert.Equal([1], read.Select(recorded => recorded.Version));
    }

    /// <summary>
    /// An append to an empty stream from a version above 0 is a conflict.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenEmptyStreamWhenAppendingFromLaterVersionThenReturnsFalse()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MigrateAsync(postgres, "store_empty_ahead", cancellationToken);
        await using var services = CreateServices(database.DataSource);
        var store = services.GetRequiredService<IJournalStore>();

        var appended = await store.AppendAsync(Order, 3, [CreateEvent(1)], cancellationToken);

        Assert.False(appended);
        Assert.Empty(await store.ReadAsync(Order, cancellationToken).ToListAsync(cancellationToken));
    }

    /// <summary>
    /// A write of several events is one transaction: when its second event conflicts, its first isn't stored either.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenConflictOnSecondEventWhenAppendingThenStoresNothing()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MigrateAsync(postgres, "store_conflict_second", cancellationToken);
        await using var services = CreateServices(database.DataSource);
        var store = services.GetRequiredService<IJournalStore>();
        await store.AppendAsync(Order, 0, [CreateEvent(1)], cancellationToken);

        // Another writer's version 3, as if it had appended between this writer's read and its write. The stream
        // never has a gap in practice; this places the conflict on the second event.
        await database.ScalarAsync<object>(
            """
            INSERT INTO journals.sales_order (organization, aggregate_id, version, id, source, type, datacontenttype,
                authtype, authid, occurred_at, raised_at)
            VALUES ('org-01', 'order-01', 3, $1, '/sales/order', 'com.example.sales.order.placed.v1',
                'application/json', 'user', 'user-02', now(), now())
            """,
            cancellationToken,
            CreateEvent(99).Id);

        var appended = await store.AppendAsync(Order, 1, [CreateEvent(2), CreateEvent(3)], cancellationToken);
        var read = await store.ReadAsync(Order, cancellationToken).ToListAsync(cancellationToken);

        Assert.False(appended);
        Assert.Equal([CreateEvent(1).Id, CreateEvent(99).Id], read.Select(recorded => recorded.Event.Id));
    }

    /// <summary>
    /// An event id that's already in the table isn't a conflict, but an error: it throws, and nothing of the write is
    /// stored.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenDuplicateEventIdWhenAppendingThenThrowsAndStoresNothing()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MigrateAsync(postgres, "store_duplicate_id", cancellationToken);
        await using var services = CreateServices(database.DataSource);
        var store = services.GetRequiredService<IJournalStore>();
        var other = Order with { AggregateId = "order-02" };
        await store.AppendAsync(Order, 0, [CreateEvent(1)], cancellationToken);

        var exception = await Assert.ThrowsAsync<PostgresException>(
            () => store.AppendAsync(other, 0, [CreateEvent(2), CreateEvent(1)], cancellationToken));
        var read = await store.ReadAsync(other, cancellationToken).ToListAsync(cancellationToken);

        Assert.Equal(PostgresErrorCodes.UniqueViolation, exception.SqlState);
        Assert.Equal("sales_order_id_key", exception.ConstraintName);
        Assert.Empty(read);
    }

    /// <summary>
    /// An aggregate type whose journal table doesn't exist throws: the store never creates tables.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenAggregateTypeWithoutTableWhenAppendingThenThrows()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MigrateAsync(postgres, "store_no_table", cancellationToken);
        await using var services = CreateServices(database.DataSource);
        var store = services.GetRequiredService<IJournalStore>();
        var quote = Order with { AggregateType = "sales.quote" };

        var exception = await Assert.ThrowsAsync<PostgresException>(
            () => store.AppendAsync(quote, 0, [CreateEvent(1)], cancellationToken));

        Assert.Equal(PostgresErrorCodes.UndefinedTable, exception.SqlState);
    }

    /// <summary>
    /// <c>data</c> is stored in the <c>json</c> column and read back as exactly the bytes given.
    /// </summary>
    /// <param name="data">The data, as UTF-8 text.</param>
    /// <returns>A task that completes when the test has run.</returns>
    [Theory]
    [MemberData(nameof(AwkwardData))]
    public async Task GivenAwkwardDataWhenRoundTrippingThenBytesAreIdentical(string data)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var name = $"store_data_{AwkwardData.Select(row => row.Data).ToList().IndexOf(data)}";
        await using var database = await MigrateAsync(postgres, name, cancellationToken);
        await using var services = CreateServices(database.DataSource);
        var store = services.GetRequiredService<IJournalStore>();
        var bytes = Encoding.UTF8.GetBytes(data);

        await store.AppendAsync(Order, 0, [CreateEvent(1) with { Data = bytes }], cancellationToken);
        var read = await store.ReadAsync(Order, cancellationToken).SingleAsync(cancellationToken);

        Assert.Equal(bytes, read.Event.Data?.ToArray());
    }

    /// <summary>
    /// An event without <c>data</c>, referring to it instead, round-trips with no data and the attributes it has.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenEventWithoutOptionalAttributesWhenRoundTrippingThenTheyStayNull()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MigrateAsync(postgres, "store_no_data", cancellationToken);
        await using var services = CreateServices(database.DataSource);
        var store = services.GetRequiredService<IJournalStore>();
        var @event = CreateEvent(1) with
        {
            DataSchema = null,
            PartitionKey = null,
            Data = null,
            DataRef = "https://example.com/claims/1",
            CorrelationId = null,
            CausationId = null,
            TraceParent = null,
            TraceState = null,
        };

        await store.AppendAsync(Order, 0, [@event], cancellationToken);
        var read = await store.ReadAsync(Order, cancellationToken).SingleAsync(cancellationToken);

        AssertSameEvent(@event, read.Event);
        Assert.Null(read.Event.Data);
    }

    /// <summary>
    /// <c>occurred_at</c> and <c>raised_at</c> round-trip unchanged, to the microsecond, in UTC.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenMicrosecondTimesWhenRoundTrippingThenOccurredAtAndRaisedAtAreUnchanged()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MigrateAsync(postgres, "store_times", cancellationToken);
        await using var services = CreateServices(database.DataSource);
        var store = services.GetRequiredService<IJournalStore>();
        var occurredAt = new DateTimeOffset(1999, 12, 31, 23, 59, 59, TimeSpan.Zero).AddMicroseconds(999_999);
        var raisedAt = new DateTimeOffset(2026, 12, 21, 0, 0, 0, TimeSpan.Zero).AddMicroseconds(1);

        await store.AppendAsync(
            Order,
            0,
            [CreateEvent(1) with { OccurredAt = occurredAt, RaisedAt = raisedAt }],
            cancellationToken);
        var read = await store.ReadAsync(Order, cancellationToken).SingleAsync(cancellationToken);

        Assert.Equal(occurredAt.Ticks, read.Event.OccurredAt.Ticks);
        Assert.Equal(TimeSpan.Zero, read.Event.OccurredAt.Offset);
        Assert.Equal(raisedAt.Ticks, read.Event.RaisedAt.Ticks);
        Assert.Equal(TimeSpan.Zero, read.Event.RaisedAt.Offset);
    }

    /// <summary>
    /// <c>recorded_at</c> comes from the database, which sets it when the event is appended.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenAppendWhenReadingThenRecordedAtComesFromDatabase()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MigrateAsync(postgres, "store_recorded_at", cancellationToken);
        await using var services = CreateServices(database.DataSource);
        var store = services.GetRequiredService<IJournalStore>();
        await store.AppendAsync(Order, 0, [CreateEvent(1)], cancellationToken);

        var read = await store.ReadAsync(Order, cancellationToken).SingleAsync(cancellationToken);
        var stored = await database.ScalarAsync<DateTime>(
            "SELECT recorded_at FROM journals.sales_order WHERE id = $1",
            cancellationToken,
            CreateEvent(1).Id);

        Assert.Equal(stored.Ticks, read.RecordedAt.Ticks);
        Assert.Equal(TimeSpan.Zero, read.RecordedAt.Offset);
        Assert.NotEqual(read.Event.OccurredAt, read.RecordedAt);
    }

    /// <summary>
    /// The read only returns the stream's own organization and aggregate id.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenOtherOrganizationAndAggregateWhenReadingThenReturnsOnlyTheStream()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MigrateAsync(postgres, "store_isolation", cancellationToken);
        await using var services = CreateServices(database.DataSource);
        var store = services.GetRequiredService<IJournalStore>();
        await store.AppendAsync(Order, 0, [CreateEvent(1)], cancellationToken);
        await store.AppendAsync(Order with { Organization = "org-02" }, 0, [CreateEvent(2)], cancellationToken);
        await store.AppendAsync(Order with { AggregateId = "order-02" }, 0, [CreateEvent(3)], cancellationToken);

        var read = await store.ReadAsync(Order, cancellationToken).ToListAsync(cancellationToken);
        var empty = await store.ReadAsync(Order with { Organization = "org-03" }, cancellationToken)
            .ToListAsync(cancellationToken);

        Assert.Equal([CreateEvent(1).Id], read.Select(recorded => recorded.Event.Id));
        Assert.Empty(empty);
    }

    /// <summary>
    /// The read streams: it can be cancelled between events, and stops there.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenCancellationAfterFirstEventWhenReadingThenStopsWithOperationCanceledException()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MigrateAsync(postgres, "store_streaming", cancellationToken);
        await using var services = CreateServices(database.DataSource);
        var store = services.GetRequiredService<IJournalStore>();
        await store.AppendAsync(Order, 0, [CreateEvent(1), CreateEvent(2), CreateEvent(3)], cancellationToken);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        List<int> versions = [];

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await foreach (var recorded in store.ReadAsync(Order, cancellation.Token))
            {
                versions.Add(recorded.Version);
                await cancellation.CancelAsync();
            }
        });

        Assert.Equal([1], versions);
    }

    /// <summary>
    /// An organization and an aggregate id at the longest the store accepts, 256 UTF-8 bytes each, of characters that
    /// don't compress and take several bytes, fit the primary key index, and round-trip unchanged.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenUtf8KeyPartsAtMaxBytesWhenAppendingThenTheyRoundTrip()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MigrateAsync(postgres, "store_max_keys", cancellationToken);
        await using var services = CreateServices(database.DataSource);
        var store = services.GetRequiredService<IJournalStore>();

        // 64 four-byte characters each, from different code points so nothing repeats: 256 bytes.
        var stream = Order with
        {
            Organization = string.Concat(Enumerable.Range(0, 64).Select(i => char.ConvertFromUtf32(0x1F600 + i))),
            AggregateId = string.Concat(Enumerable.Range(0, 64).Select(i => char.ConvertFromUtf32(0x20000 + (i * 97)))),
        };

        var appended = await store.AppendAsync(stream, 0, [CreateEvent(1)], cancellationToken);
        var read = await store.ReadAsync(stream, cancellationToken).ToListAsync(cancellationToken);
        var stored = await database.ScalarAsync<string>(
            "SELECT organization || '|' || aggregate_id FROM journals.sales_order WHERE id = $1",
            cancellationToken,
            CreateEvent(1).Id);

        Assert.True(appended);
        Assert.Equal([CreateEvent(1).Id], read.Select(recorded => recorded.Event.Id));
        Assert.Equal($"{stream.Organization}|{stream.AggregateId}", stored);
    }

    /// <summary>
    /// Writers racing to append at the same version: exactly one wins, every other gets a conflict rather than an
    /// exception, and the stream holds only the winner's events.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenConcurrentAppendsAtSameVersionWhenAppendingThenExactlyOneSucceeds()
    {
        const int Writers = 16;
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MigrateAsync(postgres, "store_concurrent", cancellationToken);
        await using var services = CreateServices(database.DataSource);
        var store = services.GetRequiredService<IJournalStore>();
        var writes = Enumerable.Range(0, Writers)
            .Select(writer => (JournalEvent[])[CreateEvent((writer * 2) + 1), CreateEvent((writer * 2) + 2)])
            .ToList();

        var appended = await Task.WhenAll(writes.Select(events =>
            Task.Run(() => store.AppendAsync(Order, 0, events, cancellationToken), cancellationToken)));
        var read = await store.ReadAsync(Order, cancellationToken).ToListAsync(cancellationToken);

        Assert.Single(appended, result => result);
        var winner = writes[Array.IndexOf(appended, true)];
        Assert.Equal([1, 2], read.Select(recorded => recorded.Version));
        Assert.Equal(winner.Select(@event => @event.Id), read.Select(recorded => recorded.Event.Id));
    }

    /// <summary>
    /// A read that stops before its last event gives its connection back: with a pool of one connection, the next
    /// call still gets one.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenReadStoppedEarlyWhenCallingAgainThenConnectionIsReturnedToPool()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MigrateAsync(postgres, "store_read_stopped", cancellationToken);
        var connectionString = new NpgsqlConnectionStringBuilder(database.ConnectionString)
        {
            MaxPoolSize = 1,
            Timeout = 5,
        };
        await using var dataSource = NpgsqlDataSource.Create(connectionString);
        await using var services = CreateServices(dataSource);
        var store = services.GetRequiredService<IJournalStore>();
        await store.AppendAsync(Order, 0, [CreateEvent(1), CreateEvent(2), CreateEvent(3)], cancellationToken);

        var first = await store.ReadAsync(Order, cancellationToken).FirstAsync(cancellationToken);
        var appended = await store.AppendAsync(Order, 3, [CreateEvent(4)], cancellationToken);

        Assert.Equal(1, first.Version);
        Assert.True(appended);
    }

    /// <summary>
    /// The silo's role, with only <c>SELECT</c> and <c>INSERT</c>, can append and read.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenSiloRoleWithSelectAndInsertWhenAppendingAndReadingThenSucceeds()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MigrateAsync(postgres, "store_silo_role", cancellationToken);
        await using var dataSource = CreateSiloRoleDataSource(database);
        await using var services = CreateServices(dataSource);
        var store = services.GetRequiredService<IJournalStore>();

        var appended = await store.AppendAsync(Order, 0, [CreateEvent(1)], cancellationToken);
        var conflict = await store.AppendAsync(Order, 0, [CreateEvent(2)], cancellationToken);
        var read = await store.ReadAsync(Order, cancellationToken).ToListAsync(cancellationToken);

        Assert.True(appended);
        Assert.False(conflict);
        Assert.Equal([1], read.Select(recorded => recorded.Version));
    }

    /// <summary>
    /// A snapshot at a stored event is written, and read back as written when the state is the build's.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenAStoredEventWhenWritingASnapshotThenItIsReadBackAsWritten()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MigrateAsync(postgres, "store_snapshot_write", cancellationToken);
        await using var services = CreateServices(database.DataSource);
        var snapshots = services.GetRequiredService<IJournalSnapshotStore>();
        await services.GetRequiredService<IJournalStore>()
            .AppendAsync(Order, 0, [CreateEvent(1), CreateEvent(2)], cancellationToken);

        var written = await snapshots.WriteSnapshotAsync(Order, Snapshot(2, 1, "hash-a", 2), cancellationToken);
        var read = await snapshots.ReadSnapshotAsync(Order, 1, "hash-a", cancellationToken);

        Assert.True(written);
        Assert.Equal(JournalSnapshotStatus.Usable, read.Status);
        Assert.NotNull(read.Snapshot);
        Assert.Equal((2, 1, "hash-a"), (read.Snapshot.Version, read.Snapshot.StateVersion, read.Snapshot.StateHash));
        Assert.Equal(State(2), Encoding.UTF8.GetString(read.Snapshot.Data.Span));
    }

    /// <summary>
    /// A snapshot at a version the stream hasn't reached is never written, and a stream without one has none.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenNoEventAtTheVersionWhenWritingASnapshotThenNothingIsWritten()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MigrateAsync(postgres, "store_snapshot_no_event", cancellationToken);
        await using var services = CreateServices(database.DataSource);
        var snapshots = services.GetRequiredService<IJournalSnapshotStore>();
        await services.GetRequiredService<IJournalStore>().AppendAsync(Order, 0, [CreateEvent(1)], cancellationToken);

        var written = await snapshots.WriteSnapshotAsync(Order, Snapshot(2, 1, "hash-a", 2), cancellationToken);
        var read = await snapshots.ReadSnapshotAsync(Order, 1, "hash-a", cancellationToken);

        Assert.False(written);
        Assert.Equal(new JournalSnapshotRead(JournalSnapshotStatus.Missing, null), read);
    }

    /// <summary>
    /// A later snapshot of the same state replaces an earlier one, and an earlier one never replaces a later one.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenTheSameStateWhenWritingSnapshotsThenOnlyALaterOneReplacesTheStoredOne()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MigrateAsync(postgres, "store_snapshot_forward", cancellationToken);
        await using var services = CreateServices(database.DataSource);
        var snapshots = services.GetRequiredService<IJournalSnapshotStore>();
        await services.GetRequiredService<IJournalStore>()
            .AppendAsync(Order, 0, [CreateEvent(1), CreateEvent(2), CreateEvent(3)], cancellationToken);

        var first = await snapshots.WriteSnapshotAsync(Order, Snapshot(1, 1, "hash-a", 1), cancellationToken);
        var later = await snapshots.WriteSnapshotAsync(Order, Snapshot(3, 1, "hash-a", 3), cancellationToken);
        var earlier = await snapshots.WriteSnapshotAsync(Order, Snapshot(2, 1, "hash-a", 2), cancellationToken);
        var same = await snapshots.WriteSnapshotAsync(Order, Snapshot(3, 1, "hash-a", 3), cancellationToken);
        var read = await snapshots.ReadSnapshotAsync(Order, 1, "hash-a", cancellationToken);

        Assert.Equal((true, true, false, false), (first, later, earlier, same));
        Assert.Equal(3, read.Snapshot?.Version);
    }

    /// <summary>
    /// A snapshot of another state version or state hash replaces the stored one, even at an earlier version, and
    /// the replaced one is no longer read.
    /// </summary>
    /// <param name="stateVersion">The new snapshot's state version.</param>
    /// <param name="stateHash">The new snapshot's state hash.</param>
    /// <returns>A task that completes when the test has run.</returns>
    [Theory]
    [InlineData(2, "hash-a")]
    [InlineData(1, "hash-b")]
    public async Task GivenAnotherStateWhenWritingAnEarlierSnapshotThenItReplacesTheStoredOne(
        int stateVersion,
        string stateHash)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MigrateAsync(
            postgres,
            $"store_snapshot_other_state_{stateVersion}",
            cancellationToken);
        await using var services = CreateServices(database.DataSource);
        var snapshots = services.GetRequiredService<IJournalSnapshotStore>();
        await services.GetRequiredService<IJournalStore>()
            .AppendAsync(Order, 0, [CreateEvent(1), CreateEvent(2), CreateEvent(3)], cancellationToken);
        await snapshots.WriteSnapshotAsync(Order, Snapshot(3, 1, "hash-a", 3), cancellationToken);

        var written = await snapshots.WriteSnapshotAsync(
            Order,
            Snapshot(1, stateVersion, stateHash, 1),
            cancellationToken);
        var current = await snapshots.ReadSnapshotAsync(Order, stateVersion, stateHash, cancellationToken);
        var old = await snapshots.ReadSnapshotAsync(Order, 1, "hash-a", cancellationToken);

        Assert.True(written);
        Assert.Equal(1, current.Snapshot?.Version);
        Assert.Equal(new JournalSnapshotRead(JournalSnapshotStatus.StateMismatch, null), old);
    }

    /// <summary>
    /// A snapshot whose event is no longer stored, or is another event at its version, as after an erasure and new
    /// events, isn't read.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenTheSnapshotsEventIsGoneOrReplacedWhenReadingThenItIsAnEventMismatch()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MigrateAsync(postgres, "store_snapshot_event_gone", cancellationToken);
        await using var services = CreateServices(database.DataSource);
        var store = services.GetRequiredService<IJournalStore>();
        var snapshots = services.GetRequiredService<IJournalSnapshotStore>();
        await store.AppendAsync(Order, 0, [CreateEvent(1), CreateEvent(2)], cancellationToken);
        await snapshots.WriteSnapshotAsync(Order, Snapshot(2, 1, "hash-a", 2), cancellationToken);

        await database.ScalarAsync<object>("DELETE FROM journals.sales_order", cancellationToken);
        var gone = await snapshots.ReadSnapshotAsync(Order, 1, "hash-a", cancellationToken);
        await store.AppendAsync(Order, 0, [CreateEvent(11), CreateEvent(12)], cancellationToken);
        var replaced = await snapshots.ReadSnapshotAsync(Order, 1, "hash-a", cancellationToken);

        Assert.Equal(new JournalSnapshotRead(JournalSnapshotStatus.EventMismatch, null), gone);
        Assert.Equal(new JournalSnapshotRead(JournalSnapshotStatus.EventMismatch, null), replaced);
    }

    /// <summary>
    /// The read after a version returns the events past it, in version order.
    /// </summary>
    /// <param name="version">The version to read after.</param>
    /// <param name="expected">The versions read.</param>
    /// <returns>A task that completes when the test has run.</returns>
    [Theory]
    [InlineData(0, new[] { 1, 2, 3 })]
    [InlineData(2, new[] { 3 })]
    [InlineData(3, new int[0])]
    public async Task GivenAStreamWhenReadingAfterAVersionThenReturnsTheLaterEventsInOrder(int version, int[] expected)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MigrateAsync(postgres, $"store_read_after_{version}", cancellationToken);
        await using var services = CreateServices(database.DataSource);
        await services.GetRequiredService<IJournalStore>()
            .AppendAsync(Order, 0, [CreateEvent(1), CreateEvent(2), CreateEvent(3)], cancellationToken);

        var read = await services.GetRequiredService<IJournalSnapshotStore>()
            .ReadAfterAsync(Order, version, cancellationToken)
            .ToListAsync(cancellationToken);

        Assert.Equal(expected, read.Select(recorded => recorded.Version));
        Assert.All(read, recorded => AssertSameEvent(CreateEvent(recorded.Version), recorded.Event));
    }

    /// <summary>
    /// The silo's role, with <c>SELECT</c>, <c>INSERT</c>, and <c>UPDATE</c> on the snapshot table, can write a
    /// snapshot, replace it, and read it.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenSiloRoleWhenWritingReplacingAndReadingASnapshotThenSucceeds()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MigrateAsync(postgres, "store_snapshot_silo_role", cancellationToken);
        await using var dataSource = CreateSiloRoleDataSource(database);
        await using var services = CreateServices(dataSource);
        var snapshots = services.GetRequiredService<IJournalSnapshotStore>();
        await services.GetRequiredService<IJournalStore>()
            .AppendAsync(Order, 0, [CreateEvent(1), CreateEvent(2)], cancellationToken);

        var written = await snapshots.WriteSnapshotAsync(Order, Snapshot(1, 1, "hash-a", 1), cancellationToken);
        var replaced = await snapshots.WriteSnapshotAsync(Order, Snapshot(2, 1, "hash-a", 2), cancellationToken);
        var read = await snapshots.ReadSnapshotAsync(Order, 1, "hash-a", cancellationToken);

        Assert.Equal((true, true), (written, replaced));
        Assert.Equal(2, read.Snapshot?.Version);
    }

    private static string State(int number) => $"{{\"number\": {number}}}";

    private static JournalSnapshot Snapshot(int version, int stateVersion, string stateHash, int number) =>
        new(version, stateVersion, stateHash, Encoding.UTF8.GetBytes(State(number)));
}
