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
    private static readonly Dictionary<string, Exception> Unavailable = new(StringComparer.Ordinal)
    {
        ["connection refused"] =
            new NpgsqlException("Failed to connect.", new SocketException((int)SocketError.ConnectionRefused)),
        ["timeout"] = new NpgsqlException("Timed out.", new TimeoutException()),
        ["connection failure"] = Postgres(PostgresErrorCodes.ConnectionFailure),
        ["connection exception"] = Postgres(PostgresErrorCodes.ConnectionException),
        ["cannot connect now"] = Postgres(PostgresErrorCodes.CannotConnectNow),
        ["too many connections"] = Postgres(PostgresErrorCodes.TooManyConnections),
    };

    private static readonly Dictionary<string, Exception> Permanent = new(StringComparer.Ordinal)
    {
        ["protocol error"] = new NpgsqlException("Protocol error."),
        ["invalid password"] = Postgres(PostgresErrorCodes.InvalidPassword),
        ["invalid catalog name"] = Postgres(PostgresErrorCodes.InvalidCatalogName),
        ["undefined table"] = Postgres(PostgresErrorCodes.UndefinedTable),
        ["insufficient privilege"] = Postgres(PostgresErrorCodes.InsufficientPrivilege),
        ["bug"] = new InvalidOperationException("Bug."),
    };

    /// <summary>
    /// Gets the names of errors that pass: the database is down, starting, or out of connections.
    /// </summary>
    /// <value>The error names.</value>
    public static TheoryData<string> UnavailableErrors { get; } = [.. Unavailable.Keys];

    /// <summary>
    /// Gets the names of errors that don't pass: retrying wouldn't change them.
    /// </summary>
    /// <value>The error names.</value>
    public static TheoryData<string> PermanentErrors { get; } = [.. Permanent.Keys];

    /// <summary>
    /// An error that passes is the journal being unavailable.
    /// </summary>
    /// <param name="error">The error's name.</param>
    [Theory]
    [MemberData(nameof(UnavailableErrors))]
    public void GivenErrorThatPassesWhenClassifyingThenIsUnavailable(string error) =>
        Assert.True(PostgreSqlJournalValidator.IsUnavailable(Unavailable[error]));

    /// <summary>
    /// An error that doesn't pass isn't, so it stops the silo at once.
    /// </summary>
    /// <param name="error">The error's name.</param>
    [Theory]
    [MemberData(nameof(PermanentErrors))]
    public void GivenErrorThatLastsWhenClassifyingThenIsNotUnavailable(string error) =>
        Assert.False(PostgreSqlJournalValidator.IsUnavailable(Permanent[error]));

    private static PostgresException Postgres(string sqlState) => new("Failed.", "FATAL", "FATAL", sqlState);
}
