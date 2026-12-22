// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Tests.PostgreSQL.Journal;

extern alias store;

using System.Net.Sockets;
using Npgsql;
using store::Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Journal;
using Xunit;

/// <summary>
/// Tests which errors the PostgreSQL journal validator takes for a journal it can't reach right now, which the silo
/// retries, and which it lets through, which stop the silo at once. The checks themselves run on PostgreSQL, in the
/// integration tests.
/// </summary>
public class PostgreSqlJournalValidatorTests
{
    /// <summary>
    /// Gets errors that pass: the database is down, starting, or out of connections.
    /// </summary>
    /// <value>The errors.</value>
    public static TheoryData<Exception> UnavailableErrors { get; } =
    [
        new NpgsqlException("Failed to connect.", new SocketException((int)SocketError.ConnectionRefused)),
        new NpgsqlException("Timed out.", new TimeoutException()),
        Postgres(PostgresErrorCodes.ConnectionFailure),
        Postgres(PostgresErrorCodes.ConnectionException),
        Postgres(PostgresErrorCodes.CannotConnectNow),
        Postgres(PostgresErrorCodes.TooManyConnections),
    ];

    /// <summary>
    /// Gets errors that don't pass: retrying wouldn't change them.
    /// </summary>
    /// <value>The errors.</value>
    public static TheoryData<Exception> PermanentErrors { get; } =
    [
        new NpgsqlException("Protocol error."),
        Postgres(PostgresErrorCodes.InvalidPassword),
        Postgres(PostgresErrorCodes.InvalidCatalogName),
        Postgres(PostgresErrorCodes.UndefinedTable),
        Postgres(PostgresErrorCodes.InsufficientPrivilege),
        new InvalidOperationException("Bug."),
    ];

    /// <summary>
    /// An error that passes is the journal being unavailable.
    /// </summary>
    /// <param name="error">The error.</param>
    [Theory]
    [MemberData(nameof(UnavailableErrors))]
    public void GivenErrorThatPassesWhenClassifyingThenIsUnavailable(Exception error) =>
        Assert.True(PostgreSqlJournalValidator.IsUnavailable(error));

    /// <summary>
    /// An error that doesn't pass isn't, so it stops the silo at once.
    /// </summary>
    /// <param name="error">The error.</param>
    [Theory]
    [MemberData(nameof(PermanentErrors))]
    public void GivenErrorThatLastsWhenClassifyingThenIsNotUnavailable(Exception error) =>
        Assert.False(PostgreSqlJournalValidator.IsUnavailable(error));

    private static PostgresException Postgres(string sqlState) => new("Failed.", "FATAL", "FATAL", sqlState);
}
