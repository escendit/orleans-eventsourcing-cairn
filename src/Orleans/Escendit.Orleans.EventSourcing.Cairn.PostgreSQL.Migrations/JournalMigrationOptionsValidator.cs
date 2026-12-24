// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Migrations;

using Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Journal;
using Microsoft.Extensions.Options;

/// <summary>
/// Validates <see cref="JournalMigrationOptions"/>: both names are simple identifiers, the schema isn't
/// <c>journals</c>, <c>snapshots</c>, or <c>relays</c>, the table name leaves room for its unique index,
/// <c>&lt;table&gt;_version_key</c>, within PostgreSQL's 63-byte limit, and the lock timeout is whole milliseconds
/// that PostgreSQL's <c>lock_timeout</c> can hold, and not zero, which it reads as no timeout.
/// </summary>
internal sealed class JournalMigrationOptionsValidator : IValidateOptions<JournalMigrationOptions>
{
    /// <inheritdoc />
    public ValidateOptionsResult Validate(string? name, JournalMigrationOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        List<string> failures = [];
        if (!PostgreSqlIdentifier.IsSimple(options.VersionTableSchemaName))
        {
            failures.Add(
                $"{nameof(JournalMigrationOptions.VersionTableSchemaName)} '{options.VersionTableSchemaName}' must "
                + $"match ^[a-z][a-z0-9_]*$ and be at most {PostgreSqlIdentifier.MaxBytes} bytes long.");
        }
        else if (options.VersionTableSchemaName is JournalSchema.Name or SnapshotSchema.Name or RelaySchema.Name)
        {
            failures.Add(
                $"{nameof(JournalMigrationOptions.VersionTableSchemaName)} must not be "
                + $"'{options.VersionTableSchemaName}', which Cairn's migrations create and drop.");
        }

        var maxTableNameBytes = PostgreSqlIdentifier.MaxBytes - JournalVersionTableMetaData.UniqueIndexSuffix.Length;
        if (!PostgreSqlIdentifier.IsSimple(options.VersionTableName)
            || options.VersionTableName.Length > maxTableNameBytes)
        {
            failures.Add(
                $"{nameof(JournalMigrationOptions.VersionTableName)} '{options.VersionTableName}' must match "
                + $"^[a-z][a-z0-9_]*$ and be at most {maxTableNameBytes} bytes long.");
        }

        if (options.LockTimeout <= TimeSpan.Zero
            || options.LockTimeout.Ticks % TimeSpan.TicksPerMillisecond != 0
            || options.LockTimeout.Ticks / TimeSpan.TicksPerMillisecond > int.MaxValue)
        {
            failures.Add(
                $"{nameof(JournalMigrationOptions.LockTimeout)} '{options.LockTimeout}' must be whole milliseconds, "
                + $"from 1 to {int.MaxValue}.");
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }
}
