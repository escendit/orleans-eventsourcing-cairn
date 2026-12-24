// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Tests.Migrations;

using Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Migrations;
using Xunit;

/// <summary>
/// Tests which names of Cairn's version table are accepted.
/// </summary>
public class JournalMigrationOptionsValidatorTests
{
    /// <summary>
    /// Gets names that aren't simple identifiers: not <c>^[a-z][a-z0-9_]*$</c>, or longer than 63 bytes.
    /// </summary>
    /// <value>The rejected names.</value>
    public static TheoryData<string> InvalidNames { get; } =
    [
        string.Empty,
        "Public",
        "1cairn",
        "cairn-version",
        "cairn version",
        "cairn\"version",
        "cairn\n",
        new string('c', 64),
    ];

    /// <summary>
    /// The defaults, <c>public.cairn_version_info</c>, are valid.
    /// </summary>
    [Fact]
    public void GivenDefaultOptionsWhenValidatingThenSucceeds()
    {
        var options = new JournalMigrationOptions();

        var result = new JournalMigrationOptionsValidator().Validate(name: null, options);

        Assert.True(result.Succeeded, result.FailureMessage);
        Assert.Equal("public", options.VersionTableSchemaName);
        Assert.Equal("cairn_version_info", options.VersionTableName);
    }

    /// <summary>
    /// Other simple names are valid.
    /// </summary>
    [Fact]
    public void GivenOtherSimpleNamesWhenValidatingThenSucceeds()
    {
        var options = new JournalMigrationOptions
        {
            VersionTableSchemaName = "cairn",
            VersionTableName = "version_info",
        };

        var result = new JournalMigrationOptionsValidator().Validate(name: null, options);

        Assert.True(result.Succeeded, result.FailureMessage);
    }

    /// <summary>
    /// A schema name that isn't a simple identifier is rejected.
    /// </summary>
    /// <param name="schemaName">The schema name.</param>
    [Theory]
    [MemberData(nameof(InvalidNames))]
    public void GivenInvalidSchemaNameWhenValidatingThenFails(string schemaName)
    {
        var options = new JournalMigrationOptions { VersionTableSchemaName = schemaName };

        var result = new JournalMigrationOptionsValidator().Validate(name: null, options);

        Assert.True(result.Failed);
        Assert.Contains(nameof(JournalMigrationOptions.VersionTableSchemaName), result.FailureMessage, StringComparison.Ordinal);
    }

    /// <summary>
    /// The version table can't live in the <c>journals</c> schema, which Cairn's first migration creates and drops, or
    /// in the <c>snapshots</c> or <c>relays</c> schema, which later ones create, and fail to if they exist.
    /// </summary>
    /// <param name="schemaName">The schema Cairn owns.</param>
    [Theory]
    [InlineData("journals")]
    [InlineData("snapshots")]
    [InlineData("relays")]
    public void GivenCairnsSchemaWhenValidatingThenFails(string schemaName)
    {
        var options = new JournalMigrationOptions { VersionTableSchemaName = schemaName };

        var result = new JournalMigrationOptionsValidator().Validate(name: null, options);

        Assert.True(result.Failed);
        Assert.Contains(nameof(JournalMigrationOptions.VersionTableSchemaName), result.FailureMessage, StringComparison.Ordinal);
    }

    /// <summary>
    /// A table name that isn't a simple identifier is rejected.
    /// </summary>
    /// <param name="tableName">The table name.</param>
    [Theory]
    [MemberData(nameof(InvalidNames))]
    public void GivenInvalidTableNameWhenValidatingThenFails(string tableName)
    {
        var options = new JournalMigrationOptions { VersionTableName = tableName };

        var result = new JournalMigrationOptionsValidator().Validate(name: null, options);

        Assert.True(result.Failed);
        Assert.Contains(nameof(JournalMigrationOptions.VersionTableName), result.FailureMessage, StringComparison.Ordinal);
    }

    /// <summary>
    /// The table name leaves room for its unique index, <c>&lt;table&gt;_version_key</c>, within 63 bytes.
    /// </summary>
    /// <param name="length">The table name's length.</param>
    /// <param name="expected">Whether it's accepted.</param>
    [Theory]
    [InlineData(51, true)]
    [InlineData(52, false)]
    public void GivenTableNameNearTheLimitWhenValidatingThenLeavesRoomForTheIndexName(int length, bool expected)
    {
        var options = new JournalMigrationOptions { VersionTableName = new string('v', length) };

        var result = new JournalMigrationOptionsValidator().Validate(name: null, options);

        Assert.Equal(expected, result.Succeeded);
    }

    /// <summary>
    /// Null names fail validation, rather than throwing from inside it.
    /// </summary>
    [Fact]
    public void GivenNullNamesWhenValidatingThenFails()
    {
        var options = new JournalMigrationOptions { VersionTableSchemaName = null!, VersionTableName = null! };

        var result = new JournalMigrationOptionsValidator().Validate(name: null, options);

        Assert.True(result.Failed);
        Assert.Contains(nameof(JournalMigrationOptions.VersionTableSchemaName), result.FailureMessage, StringComparison.Ordinal);
        Assert.Contains(nameof(JournalMigrationOptions.VersionTableName), result.FailureMessage, StringComparison.Ordinal);
    }

    /// <summary>
    /// Null options are rejected.
    /// </summary>
    [Fact]
    public void GivenNullOptionsWhenValidatingThenThrowsArgumentNullException()
    {
        var validator = new JournalMigrationOptionsValidator();

        Assert.Throws<ArgumentNullException>(() => validator.Validate(name: null, null!));
    }

    /// <summary>
    /// The lock timeout of Cairn's migrations is 5 seconds by default.
    /// </summary>
    [Fact]
    public void GivenDefaultOptionsWhenReadingTheLockTimeoutThenItIsFiveSeconds()
    {
        var options = new JournalMigrationOptions();

        Assert.Equal(TimeSpan.FromSeconds(5), options.LockTimeout);
    }

    /// <summary>
    /// A lock timeout of whole milliseconds, from one millisecond up to <see cref="int.MaxValue"/> milliseconds, is
    /// accepted.
    /// </summary>
    /// <param name="milliseconds">The lock timeout, in milliseconds.</param>
    [Theory]
    [InlineData(1L)]
    [InlineData(100L)]
    [InlineData(int.MaxValue)]
    public void GivenLockTimeoutInRangeWhenValidatingThenSucceeds(long milliseconds)
    {
        var options = new JournalMigrationOptions { LockTimeout = TimeSpan.FromMilliseconds(milliseconds) };

        var result = new JournalMigrationOptionsValidator().Validate(name: null, options);

        Assert.True(result.Succeeded, result.FailureMessage);
    }

    /// <summary>
    /// A lock timeout of zero, which PostgreSQL reads as no timeout, a negative one, one with a fraction of a
    /// millisecond, or one longer than PostgreSQL's limit, is rejected.
    /// </summary>
    /// <param name="ticks">The lock timeout, in ticks.</param>
    [Theory]
    [InlineData(0L)]
    [InlineData(-TimeSpan.TicksPerMillisecond)]
    [InlineData(TimeSpan.TicksPerMillisecond + 1)]
    [InlineData((int.MaxValue + 1L) * TimeSpan.TicksPerMillisecond)]
    public void GivenLockTimeoutOutOfRangeWhenValidatingThenFails(long ticks)
    {
        var options = new JournalMigrationOptions { LockTimeout = TimeSpan.FromTicks(ticks) };

        var result = new JournalMigrationOptionsValidator().Validate(name: null, options);

        Assert.True(result.Failed);
        Assert.Contains(nameof(JournalMigrationOptions.LockTimeout), result.FailureMessage, StringComparison.Ordinal);
    }
}
