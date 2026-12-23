// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.PostgreSQL;

using Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Journal.Applications.Sales;
using Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Migrations;
using Escendit.Orleans.EventSourcing.Cairn.Journal;
using Escendit.Orleans.EventSourcing.Cairn.PostgreSQL;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

/// <summary>
/// A database of its own for one test of the journal store, migrated with Cairn's migrations and the <c>Sales</c>
/// application's (<c>sales.order</c>, granted to <see cref="M20261221130000CreateSalesOrderJournal.Role"/>, and
/// <c>sales.invoice</c>), with events and services to test with.
/// </summary>
public static class JournalStoreDatabase
{
    /// <summary>
    /// The time the test events occurred at, in UTC, with microseconds.
    /// </summary>
    public static readonly DateTimeOffset OccurredAt = new DateTimeOffset(2026, 12, 21, 9, 30, 15, TimeSpan.Zero)
        .AddMicroseconds(123_456);

    /// <summary>
    /// The time the test events were raised at, in UTC, with microseconds.
    /// </summary>
    public static readonly DateTimeOffset RaisedAt = OccurredAt.AddMicroseconds(654_321);

    private static readonly string Applications = typeof(M20261221130000CreateSalesOrderJournal).Namespace!;

    /// <summary>
    /// Creates and migrates a database for one test.
    /// </summary>
    /// <param name="postgres">The PostgreSQL server.</param>
    /// <param name="name">The database name, unique to the test.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The database.</returns>
    public static async Task<JournalDatabase> MigrateAsync(
        PostgreSqlContainerFixture postgres,
        string name,
        CancellationToken cancellationToken)
    {
        var database = await JournalDatabase.CreateAsync(postgres, name, cancellationToken);
        await database.EnsureRoleAsync(M20261221130000CreateSalesOrderJournal.Role, cancellationToken);
        database.MigrateCairnUp();
        database.MigrateApplicationUp(Applications);
        return database;
    }

    /// <summary>
    /// Creates a service provider with a data source and the journal store, as an application registers them.
    /// </summary>
    /// <param name="dataSource">The data source, which the caller disposes.</param>
    /// <returns>The service provider.</returns>
    public static ServiceProvider CreateServices(NpgsqlDataSource dataSource) =>
        new ServiceCollection()
            .AddSingleton(dataSource)
            .AddCairnPostgreSqlJournal()
            .BuildServiceProvider();

    /// <summary>
    /// Creates a data source whose connections act as the silo's role, which has only <c>SELECT</c> and
    /// <c>INSERT</c> on <c>sales.order</c>.
    /// </summary>
    /// <param name="database">The database.</param>
    /// <returns>The data source, which the caller disposes.</returns>
    public static NpgsqlDataSource CreateSiloRoleDataSource(JournalDatabase database)
    {
        ArgumentNullException.ThrowIfNull(database);
        const string setRole = $"SET ROLE {M20261221130000CreateSalesOrderJournal.Role}";

        // The role is set once per physical connection, so a pooled connection must keep it: by default, Npgsql
        // resets a connection's session (DISCARD ALL) when it goes back to the pool, which resets the role too.
        var builder = new NpgsqlDataSourceBuilder(database.ConnectionString);
        builder.ConnectionStringBuilder.NoResetOnClose = true;
        return builder
            .UsePhysicalConnectionInitializer(
                connection =>
                {
                    using var command = new NpgsqlCommand(setRole, connection);
                    command.ExecuteNonQuery();
                },
                async connection =>
                {
                    await using var command = new NpgsqlCommand(setRole, connection);
                    await command.ExecuteNonQueryAsync();
                })
            .Build();
    }

    /// <summary>
    /// Creates a test event with every attribute set, and a unique id from <paramref name="number"/>.
    /// </summary>
    /// <param name="number">A number unique to the event within its table.</param>
    /// <returns>The event.</returns>
    public static JournalEvent CreateEvent(int number) => new()
    {
        Id = new Guid($"01940000-0000-7000-8000-{number:D12}"),
        Source = "/sales/order",
        Type = "com.example.sales.order.placed.v1",
        DataContentType = "application/json",
        DataSchema = "https://example.com/schemas/sales/order/placed/v1",
        PartitionKey = "org-01",
        Data = System.Text.Encoding.UTF8.GetBytes($"{{\"number\": {number}}}"),
        CorrelationId = new Guid($"01940000-0000-7000-9000-{number:D12}"),
        CausationId = new Guid($"01940000-0000-7000-a000-{number:D12}"),
        TraceParent = "00-0af7651916cd43dd8448eb211c80319c-b7ad6b7169203331-01",
        TraceState = "vendor=value",
        AuthType = "user",
        AuthId = "user-01",
        OccurredAt = OccurredAt,
        RaisedAt = RaisedAt,
    };

    /// <summary>
    /// Asserts that a read event is the appended one: every attribute equal, and <c>data</c> the same bytes.
    /// </summary>
    /// <param name="expected">The appended event.</param>
    /// <param name="actual">The read event.</param>
    public static void AssertSameEvent(JournalEvent expected, JournalEvent actual)
    {
        ArgumentNullException.ThrowIfNull(expected);
        ArgumentNullException.ThrowIfNull(actual);

        // JournalEvent compares Data by reference, so compare the bytes apart.
        Xunit.Assert.Equal(expected with { Data = null }, actual with { Data = null });
        Xunit.Assert.Equal(expected.Data?.ToArray(), actual.Data?.ToArray());
    }
}
