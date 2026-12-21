// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Tests.Migrations.Journal;

using Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Migrations.Journal;
using Xunit;

/// <summary>
/// Tests how identifiers that aren't derived from an aggregate type, such as a role name, are checked and quoted.
/// </summary>
public class PostgreSqlIdentifierTests
{
    /// <summary>
    /// Gets identifiers that can't be quoted: empty, white space, a NUL, or longer than 63 bytes in UTF-8.
    /// </summary>
    /// <value>The rejected identifiers.</value>
    public static TheoryData<string> InvalidIdentifiers { get; } = new()
    {
        string.Empty,
        " ",
        "app\0silo",
        new string('r', 64),
        new string('\u00e9', 32),
    };

    /// <summary>
    /// An identifier is wrapped in double quotes, and a double quote inside it is doubled.
    /// </summary>
    /// <param name="identifier">The identifier.</param>
    /// <param name="expected">The expected quoted identifier.</param>
    [Theory]
    [InlineData("app_silo", "\"app_silo\"")]
    [InlineData("App Silo", "\"App Silo\"")]
    [InlineData("app\"silo", "\"app\"\"silo\"")]
    [InlineData("\"; DROP TABLE x; --", "\"\"\"; DROP TABLE x; --\"")]
    public void GivenIdentifierWhenQuotingThenWrapsInDoubleQuotesAndDoublesInnerQuotes(
        string identifier,
        string expected)
    {
        var quoted = PostgreSqlIdentifier.Quote(identifier, nameof(identifier));

        Assert.Equal(expected, quoted);
    }

    /// <summary>
    /// An identifier that is empty, white space, holds a NUL, or is longer than 63 bytes is rejected.
    /// </summary>
    /// <param name="identifier">The identifier.</param>
    [Theory]
    [MemberData(nameof(InvalidIdentifiers))]
    public void GivenInvalidIdentifierWhenQuotingThenThrowsArgumentException(string identifier)
    {
        var exception = Assert.Throws<ArgumentException>(() => PostgreSqlIdentifier.Quote(identifier, "role"));

        Assert.Equal("role", exception.ParamName);
    }

    /// <summary>
    /// An identifier of exactly 63 bytes in UTF-8 is accepted.
    /// </summary>
    [Fact]
    public void GivenIdentifierOf63BytesWhenQuotingThenIsAccepted()
    {
        var identifier = new string('\u00e9', 31) + "x";

        var quoted = PostgreSqlIdentifier.Quote(identifier, "role");

        Assert.Equal("\"" + identifier + "\"", quoted);
    }

    /// <summary>
    /// A simple identifier matches <c>^[a-z][a-z0-9_]*$</c> and fits 63 bytes.
    /// </summary>
    /// <param name="identifier">The identifier.</param>
    /// <param name="expected">Whether it's simple.</param>
    [Theory]
    [InlineData("journal", true)]
    [InlineData("cairn_version_info", true)]
    [InlineData("v2", true)]
    [InlineData("", false)]
    [InlineData("Journal", false)]
    [InlineData("2journal", false)]
    [InlineData("journal-x", false)]
    [InlineData("journal\n", false)]
    public void GivenIdentifierWhenCheckingIfSimpleThenMatchesTheRule(string identifier, bool expected)
    {
        var isSimple = PostgreSqlIdentifier.IsSimple(identifier);

        Assert.Equal(expected, isSimple);
    }

    /// <summary>
    /// A simple identifier may be 63 bytes long, but not 64.
    /// </summary>
    /// <param name="length">The identifier's length.</param>
    /// <param name="expected">Whether it's simple.</param>
    [Theory]
    [InlineData(63, true)]
    [InlineData(64, false)]
    public void GivenIdentifierAtTheLengthLimitWhenCheckingIfSimpleThenOnlyFitsUpTo63Bytes(int length, bool expected)
    {
        var isSimple = PostgreSqlIdentifier.IsSimple(new string('j', length));

        Assert.Equal(expected, isSimple);
    }
}
