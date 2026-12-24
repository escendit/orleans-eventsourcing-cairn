// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Relay;

using Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Relay.Contract;
using Npgsql;

/// <summary>
/// An append whose transaction has inserted its event and is still open, so a test chooses when it commits: the
/// event has its <c>position</c>, but no reader can see it yet.
/// </summary>
public sealed class PendingAppend : IPendingAppend
{
    private readonly NpgsqlConnection _connection;
    private readonly NpgsqlTransaction _transaction;

    private PendingAppend(NpgsqlConnection connection, NpgsqlTransaction transaction)
    {
        _connection = connection;
        _transaction = transaction;
    }

    /// <summary>
    /// Begins a transaction on its own connection.
    /// </summary>
    /// <param name="dataSource">The data source.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The open transaction.</returns>
    public static async Task<PendingAppend> BeginAsync(NpgsqlDataSource dataSource, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        var transaction = await connection.BeginTransactionAsync(cancellationToken);
        return new PendingAppend(connection, transaction);
    }

    /// <summary>
    /// Runs a statement in the transaction.
    /// </summary>
    /// <param name="sql">The statement, with positional parameters.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <param name="parameters">The parameter values.</param>
    /// <returns>The statement's first value, if any.</returns>
    public async Task<object?> ExecuteAsync(string sql, CancellationToken cancellationToken, params object[] parameters)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        await using var batch = new NpgsqlBatch(_connection, _transaction);
        var command = new NpgsqlBatchCommand(sql);
        foreach (var parameter in parameters)
        {
            command.Parameters.Add(new NpgsqlParameter { Value = parameter });
        }

        batch.BatchCommands.Add(command);
        return await batch.ExecuteScalarAsync(cancellationToken);
    }

    /// <inheritdoc />
    public Task CommitAsync(CancellationToken cancellationToken) => _transaction.CommitAsync(cancellationToken);

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await _transaction.DisposeAsync();
        await _connection.DisposeAsync();
    }
}
