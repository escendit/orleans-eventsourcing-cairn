// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.PostgreSQL;

using Microsoft.Extensions.Options;

/// <summary>
/// Validates <see cref="PostgreSqlJournalOptions"/>: a data source key, when set, isn't empty or white space.
/// </summary>
internal sealed class PostgreSqlJournalOptionsValidator : IValidateOptions<PostgreSqlJournalOptions>
{
    /// <inheritdoc />
    public ValidateOptionsResult Validate(string? name, PostgreSqlJournalOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        return options.DataSourceKey is { } key && string.IsNullOrWhiteSpace(key)
            ? ValidateOptionsResult.Fail(
                $"{nameof(PostgreSqlJournalOptions.DataSourceKey)} must not be empty or white space; leave it null for "
                + "the unkeyed NpgsqlDataSource.")
            : ValidateOptionsResult.Success;
    }
}
