// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Aggregates;

using System.Diagnostics;
using System.Text;
using Escendit.Orleans.EventSourcing.Cairn.Journal;
using Escendit.Orleans.EventSourcing.Cairn.Testing.Sales;
using Npgsql;
using OpenTelemetry;
using OpenTelemetry.Trace;
using Xunit;

/// <summary>
/// Tests the journal's telemetry on a silo: under <c>CustomStorage</c> on PostgreSQL, appends, a replay, and a lost
/// conflict are measured, and Npgsql's spans nest under the journal's; under <c>LogStorage</c>, the journal isn't
/// used, and nothing is measured.
/// </summary>
/// <param name="postgres">The PostgreSQL server.</param>
public class JournalTelemetryTests(PostgreSqlContainerFixture postgres)
{
    /// <summary>
    /// Each command's append is counted and timed, and each activation's read records its replay length: none for a
    /// new aggregate, every stored event after a reactivation.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenCommandsAndAReactivationWhenTheyRunOnPostgreSqlThenAppendsAndReplaysAreMeasured()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var silo = await AggregateSilo.StartAsync(
            postgres,
            JournalProvider.CustomStorage,
            "telemetry_replay",
            cancellationToken);
        using var metrics = new SiloMetricsCapture(silo);
        var order = silo.Order("org-01/order-telemetry");
        JournalRequestContext.SetActor("app_user", "user-01");

        await order.Place(80.00m, "CHF", cancellationToken);
        await order.AddLine("sku-1", 2, cancellationToken);
        await order.Deactivate(cancellationToken);
        await order.GetView(cancellationToken);

        Assert.Equal(
            [(0d, "activation"), (2d, "activation")],
            metrics.Of("cairn.journal.read.events").Select(read => (read.Value, read.Tags["cairn.read.reason"])));
        Assert.Equal(2, metrics.Of("cairn.journal.read.duration").Count);
        Assert.Equal(
            ["appended", "appended"],
            metrics.Of("cairn.journal.appends").Select(append => append.Tags["cairn.append.outcome"]));
        Assert.All(metrics.Of("cairn.journal.append.duration"), duration => Assert.True(duration.Value >= 0));
        Assert.Equal(2, metrics.Of("cairn.journal.append.duration").Count);
        Assert.All(metrics.Measurements, measurement =>
        {
            Assert.Equal(SalesOrderRegistration.AggregateType, measurement.Tags["cairn.aggregate.type"]);
            Assert.DoesNotContain(
                measurement.Tags.Values,
                value => $"{value}".Contains("org-01", StringComparison.Ordinal)
                    || $"{value}".Contains("order-telemetry", StringComparison.Ordinal));
        });
    }

    /// <summary>
    /// A command that loses a conflict to another writer on PostgreSQL is counted as a conflict, and the state it
    /// reloads is read as a reload, with the other writer's event in its replay length.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenAnotherWriterWhenACommandLosesTheConflictOnPostgreSqlThenTheConflictAndTheReloadAreMeasured()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var silo = await AggregateSilo.StartAsync(
            postgres,
            JournalProvider.CustomStorage,
            "telemetry_conflict",
            cancellationToken);
        using var metrics = new SiloMetricsCapture(silo);
        var order = silo.Order("org-01/order-telemetry-conflict");
        JournalRequestContext.SetActor("app_user", "user-01");
        await order.Place(80.00m, "CHF", cancellationToken);
        await silo.Store.AppendAsync(
            AggregateSilo.Stream("order-telemetry-conflict"),
            1,
            [OtherWritersLine()],
            cancellationToken);

        await order.AddLine("sku-1", 2, cancellationToken);

        Assert.Equal(1, metrics.Of("cairn.journal.conflicts").Sum(conflict => conflict.Value));
        Assert.Equal(
            ["appended", "conflict", "appended"],
            metrics.Of("cairn.journal.appends").Select(append => append.Tags["cairn.append.outcome"]));
        var reads = metrics.Of("cairn.journal.read.events");
        Assert.Equal((0d, "activation"), (reads[0].Value, reads[0].Tags["cairn.read.reason"]));
        Assert.NotEmpty(reads.Skip(1));
        Assert.All(reads.Skip(1), read => Assert.Equal("reload", read.Tags["cairn.read.reason"]));
        Assert.Contains(reads, read => read.Value == 2);
    }

    /// <summary>
    /// With a host's OpenTelemetry setup, as the README shows it with <c>AddNpgsql()</c>, every query Npgsql runs for
    /// the journal is a span under the journal's read or append.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenOpenTelemetryWithNpgsqlWhenCommandsRunOnPostgreSqlThenTheQueriesNestUnderTheJournalSpans()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var silo = await AggregateSilo.StartAsync(
            postgres,
            JournalProvider.CustomStorage,
            "telemetry_spans",
            cancellationToken);
        var database = new NpgsqlConnectionStringBuilder(silo.Database.ConnectionString).Database;
        List<Activity> spans = [];
        var order = silo.Order("org-01/order-telemetry-spans");
        JournalRequestContext.SetActor("app_user", "user-01");

        using (var tracing = Sdk.CreateTracerProviderBuilder()
            .AddSource(CairnTelemetry.ActivitySourceName)
            .AddNpgsql()
            .AddInMemoryExporter(spans)
            .Build())
        {
            await order.Place(80.00m, "CHF", cancellationToken);
            await order.AddLine("sku-1", 2, cancellationToken);
            tracing.ForceFlush();
        }

        // The provider is disposed, so the list is complete. Other tests share the process: only the queries on this
        // test's database are this test's.
        Dictionary<ActivitySpanId, Activity> journal = [];
        List<Activity> queries = [];
        foreach (var span in spans)
        {
            if (span.Source.Name == CairnTelemetry.ActivitySourceName)
            {
                journal[span.SpanId] = span;
            }
            else if (Equals(span.GetTagItem("db.namespace"), database))
            {
                queries.Add(span);
            }
        }

        Assert.NotEmpty(queries);
        Assert.All(queries, query => Assert.True(
            journal.ContainsKey(query.ParentSpanId),
            $"The query span '{query.DisplayName}' isn't under a journal span."));
        Assert.Equal(
            ["cairn.journal.append", "cairn.journal.read"],
            queries.Select(query => journal[query.ParentSpanId].OperationName).Distinct().Order());
    }

    /// <summary>
    /// With snapshots on PostgreSQL, each snapshot write is counted with its reason: after a command, on the grain's
    /// request, and in the background after a replay. Each read says whether it started from a snapshot, and its
    /// replay length is the number of events after it.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenSnapshotsWhenCommandsAndReactivationsRunOnPostgreSqlThenSnapshotsAreMeasured()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var silo = await AggregateSilo.StartAsync(
            postgres,
            JournalProvider.CustomStorageWithSnapshots,
            "telemetry_snapshots",
            cancellationToken);
        using var metrics = new SiloMetricsCapture(silo);
        var order = silo.Order("org-01/order-telemetry-snapshots");
        JournalRequestContext.SetActor("app_user", "user-01");

        await order.Place(80.00m, "CHF", cancellationToken);
        await order.AddLine("sku-1", 2, cancellationToken);
        await order.AddLine("sku-2", 1, cancellationToken);
        await order.TakeSnapshot(cancellationToken);
        await order.Deactivate(cancellationToken);
        await silo.Database.ScalarAsync<object>("DELETE FROM snapshots.sales_order", cancellationToken);
        await order.GetView(cancellationToken);
        await order.Deactivate(cancellationToken);
        for (var write = 0; write < 3; write++)
        {
            Assert.True((await silo.Snapshots.NextWriteAsync(cancellationToken)).Written);
        }

        await order.GetView(cancellationToken);

        // Stopping the silo drains its background writes, so the last one is measured.
        await silo.Cluster.StopAllSilosAsync(cancellationToken);
        Assert.Equal(
            [("command", "written"), ("read", "written"), ("request", "written")],
            metrics.Of("cairn.snapshot.writes")
                .Select(write => ($"{write.Tags["cairn.snapshot.reason"]}", $"{write.Tags["cairn.snapshot.write.outcome"]}"))
                .Order());
        Assert.Equal(3, metrics.Of("cairn.snapshot.write.duration").Count);
        Assert.Equal(
            ["missing", "missing", "used"],
            metrics.Of("cairn.snapshot.reads").Select(read => read.Tags["cairn.snapshot.read.outcome"]));
        Assert.Equal(
            [(0d, "journal"), (3d, "journal"), (0d, "snapshot")],
            metrics.Of("cairn.journal.read.events").Select(read => (read.Value, read.Tags["cairn.read.source"])));
        Assert.All(metrics.Measurements, measurement =>
            Assert.DoesNotContain(
                measurement.Tags.Values,
                value => $"{value}".Contains("org-01", StringComparison.Ordinal)
                    || $"{value}".Contains("order-telemetry", StringComparison.Ordinal)));
    }

    /// <summary>
    /// Under <c>LogStorage</c>, Orleans keeps the log and never calls the journal, so the journal measures nothing.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenLogStorageWhenCommandsRunThenTheJournalMeasuresNothing()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var silo = await AggregateSilo.StartAsync(
            postgres,
            JournalProvider.LogStorage,
            "telemetry_log",
            cancellationToken);
        using var metrics = new SiloMetricsCapture(silo);
        var order = silo.Order("org-01/order-telemetry-log");
        JournalRequestContext.SetActor("app_user", "user-01");

        await order.Place(80.00m, "CHF", cancellationToken);
        await order.AddLine("sku-1", 2, cancellationToken);

        Assert.Equal(new SalesOrderView(2, true, 80.00m, "CHF", 2), await order.GetView(cancellationToken));
        Assert.Empty(metrics.Measurements);
    }

    // A line another writer appends, with metadata of its own.
    private static JournalEvent OtherWritersLine() => new()
    {
        Id = Guid.Parse("01940000-0000-7000-b000-000000000951"),
        Source = "/sales/other-writer",
        Type = SalesOrderRegistration.LineAddedType,
        DataContentType = "application/json",
        Data = Encoding.UTF8.GetBytes("""{"sku":"sku-9","quantity":4}"""),
        AuthType = "service_account",
        AuthId = "writer-01",
        OccurredAt = AggregateSilo.StoredNow,
        RaisedAt = AggregateSilo.StoredNow,
    };
}
