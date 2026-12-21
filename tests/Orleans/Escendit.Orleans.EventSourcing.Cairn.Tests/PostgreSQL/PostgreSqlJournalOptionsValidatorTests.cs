// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Tests.PostgreSQL;

extern alias store;

using store::Escendit.Orleans.EventSourcing.Cairn.PostgreSQL;
using Xunit;

/// <summary>
/// Tests which data source keys the journal store accepts.
/// </summary>
public class PostgreSqlJournalOptionsValidatorTests
{
    /// <summary>
    /// Gets keys that are set but blank.
    /// </summary>
    /// <value>The keys.</value>
    public static TheoryData<string> BlankKeys { get; } = [string.Empty, " ", "\t"];

    /// <summary>
    /// No key, the default, means the unkeyed data source, and is valid.
    /// </summary>
    [Fact]
    public void GivenNoDataSourceKeyWhenValidatingThenSucceeds()
    {
        var result = new PostgreSqlJournalOptionsValidator().Validate(name: null, new PostgreSqlJournalOptions());

        Assert.True(result.Succeeded, result.FailureMessage);
    }

    /// <summary>
    /// A key is valid.
    /// </summary>
    [Fact]
    public void GivenDataSourceKeyWhenValidatingThenSucceeds()
    {
        var options = new PostgreSqlJournalOptions { DataSourceKey = "journal" };

        var result = new PostgreSqlJournalOptionsValidator().Validate(name: null, options);

        Assert.True(result.Succeeded, result.FailureMessage);
    }

    /// <summary>
    /// A blank key is rejected.
    /// </summary>
    /// <param name="key">The key.</param>
    [Theory]
    [MemberData(nameof(BlankKeys))]
    public void GivenBlankDataSourceKeyWhenValidatingThenFails(string key)
    {
        var options = new PostgreSqlJournalOptions { DataSourceKey = key };

        var result = new PostgreSqlJournalOptionsValidator().Validate(name: null, options);

        Assert.True(result.Failed);
        Assert.Contains(nameof(PostgreSqlJournalOptions.DataSourceKey), result.FailureMessage, StringComparison.Ordinal);
    }

    /// <summary>
    /// The eraser's options take no key, or a key, too.
    /// </summary>
    /// <param name="key">The key, or <see langword="null"/>.</param>
    [Theory]
    [InlineData(null)]
    [InlineData("journal_eraser")]
    public void GivenNoOrSetEraserDataSourceKeyWhenValidatingThenSucceeds(string? key)
    {
        var options = new PostgreSqlJournalEraserOptions { DataSourceKey = key };

        var result = new PostgreSqlJournalOptionsValidator().Validate(name: null, options);

        Assert.True(result.Succeeded, result.FailureMessage);
    }

    /// <summary>
    /// A blank eraser key is rejected.
    /// </summary>
    /// <param name="key">The key.</param>
    [Theory]
    [MemberData(nameof(BlankKeys))]
    public void GivenBlankEraserDataSourceKeyWhenValidatingThenFails(string key)
    {
        var options = new PostgreSqlJournalEraserOptions { DataSourceKey = key };

        var result = new PostgreSqlJournalOptionsValidator().Validate(name: null, options);

        Assert.True(result.Failed);
        Assert.Contains(nameof(PostgreSqlJournalEraserOptions.DataSourceKey), result.FailureMessage, StringComparison.Ordinal);
    }
}
