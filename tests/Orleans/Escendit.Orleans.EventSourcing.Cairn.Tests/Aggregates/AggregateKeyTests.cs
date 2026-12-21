// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Tests.Aggregates;

using Escendit.Orleans.EventSourcing.Cairn.Aggregates;
using Escendit.Orleans.EventSourcing.Cairn.Journal;
using Xunit;

/// <summary>
/// Tests how a grain key <c>&lt;organization&gt;/&lt;aggregate-id&gt;</c> is split into its organization and its
/// aggregate id.
/// </summary>
public class AggregateKeyTests
{
    /// <summary>
    /// Gets valid keys, with the organization and the aggregate id each holds.
    /// </summary>
    /// <value>The keys and their parts.</value>
    public static TheoryData<string, string, string> ValidKeys { get; } = new()
    {
        { "org-01/order-1", "org-01", "order-1" },
        { "org-01/orders/2026/1", "org-01", "orders/2026/1" },
        { "org-01/order/", "org-01", "order/" },
        { "組織/注文-1", "組織", "注文-1" },
        { new string('a', JournalEventGuard.MaxKeyPartBytes) + "/" + new string('b', JournalEventGuard.MaxKeyPartBytes), new string('a', JournalEventGuard.MaxKeyPartBytes), new string('b', JournalEventGuard.MaxKeyPartBytes) },
    };

    /// <summary>
    /// Gets keys that are rejected: no organization, an empty or blank part, a part over 256 bytes in UTF-8, a NUL, or
    /// a lone surrogate.
    /// </summary>
    /// <value>The keys.</value>
    public static TheoryData<string> InvalidKeys { get; } =
    [
        "order-1",
        string.Empty,
        "/order-1",
        " /order-1",
        "org-01/",
        "org-01/ ",
        new string('a', JournalEventGuard.MaxKeyPartBytes + 1) + "/order-1",
        "org-01/" + new string('b', JournalEventGuard.MaxKeyPartBytes - 1) + "é",
        "org\0/order-1",
        "org-01/order\0",
        "org\uD800/order-1",
        "org-01/order\uDC00",
    ];

    /// <summary>
    /// A valid key splits on its first <c>/</c>: the organization never holds one, the aggregate id may.
    /// </summary>
    /// <param name="key">The key.</param>
    /// <param name="organization">The expected organization.</param>
    /// <param name="aggregateId">The expected aggregate id.</param>
    [Theory]
    [MemberData(nameof(ValidKeys))]
    public void GivenAValidKeyWhenParsingThenSplitsItOnTheFirstSlash(string key, string organization, string aggregateId)
    {
        var parsed = AggregateKey.Parse(key);

        Assert.Equal(new AggregateKey(organization, aggregateId), parsed);
    }

    /// <summary>
    /// A key without an organization, or with a part the journal can't store, is rejected.
    /// </summary>
    /// <param name="key">The key.</param>
    [Theory]
    [MemberData(nameof(InvalidKeys))]
    public void GivenAnInvalidKeyWhenParsingThenThrows(string key)
    {
        var exception = Assert.Throws<ArgumentException>(() => AggregateKey.Parse(key));

        Assert.Equal("key", exception.ParamName);
    }

    /// <summary>
    /// A key without a <c>/</c> is rejected with a message that names the expected shape.
    /// </summary>
    [Fact]
    public void GivenAKeyWithoutOrganizationWhenParsingThenTheMessageNamesTheShape()
    {
        var exception = Assert.Throws<ArgumentException>(() => AggregateKey.Parse("order-1"));

        Assert.Contains("'<organization>/<aggregate-id>'", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// The key names the aggregate's stream in the journal, with the aggregate type.
    /// </summary>
    [Fact]
    public void GivenAKeyWhenNamingItsStreamThenUsesTheAggregateType()
    {
        var key = new AggregateKey("org-01", "order-1");

        var stream = key.ToStream("sales.order");

        Assert.Equal(new JournalStreamId("sales.order", "org-01", "order-1"), stream);
    }
}
