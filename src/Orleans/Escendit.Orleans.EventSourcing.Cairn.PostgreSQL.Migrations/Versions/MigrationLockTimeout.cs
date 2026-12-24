// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Migrations.Versions;

using System.Data;
using System.Globalization;

/// <summary>
/// Sets PostgreSQL's <c>lock_timeout</c> for a Cairn migration that locks journal tables, from
/// <see cref="JournalMigrationOptions.LockTimeout"/>, so that it fails rather than queue behind a long transaction
/// while every append waits behind it.
/// </summary>
internal static class MigrationLockTimeout
{
    // Constant, with the timeout as a parameter. The last argument says whether it ends with the transaction.
    private const string SetLockTimeout = "SELECT set_config('lock_timeout', @lock_timeout, @is_local)";

    /// <summary>
    /// Sets the lock timeout: for the migration's transaction when there is one, or else for the session, until
    /// <see cref="Reset"/>.
    /// </summary>
    /// <param name="connection">The migration's connection.</param>
    /// <param name="transaction">The migration's transaction, or <see langword="null"/> outside one.</param>
    /// <param name="lockTimeout">The lock timeout, in whole milliseconds, as the options validated it.</param>
    public static void Set(IDbConnection connection, IDbTransaction? transaction, TimeSpan lockTimeout)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = SetLockTimeout;
        AddParameter(
            command,
            "lock_timeout",
            ((long)lockTimeout.TotalMilliseconds).ToString(CultureInfo.InvariantCulture));
        AddParameter(command, "is_local", transaction is not null);
        command.ExecuteNonQuery();
    }

    /// <summary>
    /// Resets a lock timeout set for the session.
    /// </summary>
    /// <param name="connection">The migration's connection.</param>
    /// <param name="transaction">The migration's transaction, or <see langword="null"/> outside one.</param>
    public static void Reset(IDbConnection connection, IDbTransaction? transaction)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "RESET lock_timeout";
        command.ExecuteNonQuery();
    }

    private static void AddParameter(IDbCommand command, string name, object value)
    {
        var parameter = command.CreateParameter();
        parameter.ParameterName = name;
        parameter.Value = value;
        command.Parameters.Add(parameter);
    }
}
