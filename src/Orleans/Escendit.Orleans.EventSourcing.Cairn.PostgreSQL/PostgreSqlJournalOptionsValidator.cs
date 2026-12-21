// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.PostgreSQL;

using Microsoft.Extensions.Options;

/// <summary>
/// Validates <see cref="PostgreSqlJournalOptions"/> and <see cref="PostgreSqlJournalEraserOptions"/>: a data source
/// key, when set, isn't empty or white space.
/// </summary>
internal sealed class PostgreSqlJournalOptionsValidator
    : IValidateOptions<PostgreSqlJournalOptions>, IValidateOptions<PostgreSqlJournalEraserOptions>
{
    /// <inheritdoc />
    public ValidateOptionsResult Validate(string? name, PostgreSqlJournalOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return ValidateDataSourceKey(options.DataSourceKey);
    }

    /// <inheritdoc />
    public ValidateOptionsResult Validate(string? name, PostgreSqlJournalEraserOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return ValidateDataSourceKey(options.DataSourceKey);
    }

    private static ValidateOptionsResult ValidateDataSourceKey(string? key) =>
        key is not null && string.IsNullOrWhiteSpace(key)
            ? ValidateOptionsResult.Fail(
                $"{nameof(PostgreSqlJournalOptions.DataSourceKey)} must not be empty or white space; leave it null for "
                + "the unkeyed NpgsqlDataSource.")
            : ValidateOptionsResult.Success;
}
