// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Tests;

using Xunit;

/// <summary>
/// Tests which event journal options a silo starts with.
/// </summary>
public class EventJournalOptionsValidatorTests
{
    /// <summary>
    /// Gets sources that aren't valid: blank, white space, a NUL, a lone surrogate, or not a URI-reference.
    /// </summary>
    /// <value>The sources.</value>
    public static TheoryData<string> InvalidSources { get; } =
    [
        string.Empty,
        " ",
        "/sales/order service",
        "/sales/order\0",
        "/sales/order\uD800",
        "http://[bad",
    ];

    /// <summary>
    /// A relative or an absolute URI-reference is a valid source, with any number of attempts from 1.
    /// </summary>
    /// <param name="source">The source.</param>
    /// <param name="maxExecuteAttempts">The attempts.</param>
    [Theory]
    [InlineData("/sales/order-service", 1)]
    [InlineData("urn:example:sales", 3)]
    [InlineData("https://example.com/sales", 10)]
    public void GivenValidOptionsWhenValidatingThenSucceeds(string source, int maxExecuteAttempts)
    {
        var result = Validate(new EventJournalOptions { Source = source, MaxExecuteAttempts = maxExecuteAttempts });

        Assert.True(result.Succeeded, result.FailureMessage);
    }

    /// <summary>
    /// A source that's missing, or that the journal can't store as a CloudEvent <c>source</c>, fails.
    /// </summary>
    /// <param name="source">The source.</param>
    [Theory]
    [MemberData(nameof(InvalidSources))]
    public void GivenAnInvalidSourceWhenValidatingThenFailsNamingIt(string source)
    {
        var result = Validate(new EventJournalOptions { Source = source });

        Assert.True(result.Failed);
        Assert.Contains(nameof(EventJournalOptions.Source), result.FailureMessage, StringComparison.Ordinal);
    }

    /// <summary>
    /// A command must run at least once.
    /// </summary>
    /// <param name="maxExecuteAttempts">The attempts.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void GivenFewerThanOneAttemptWhenValidatingThenFailsNamingIt(int maxExecuteAttempts)
    {
        var result = Validate(new EventJournalOptions { Source = "/sales", MaxExecuteAttempts = maxExecuteAttempts });

        Assert.True(result.Failed);
        Assert.Contains(nameof(EventJournalOptions.MaxExecuteAttempts), result.FailureMessage, StringComparison.Ordinal);
    }

    /// <summary>
    /// Every problem is reported at once.
    /// </summary>
    [Fact]
    public void GivenTwoProblemsWhenValidatingThenReportsBoth()
    {
        var result = Validate(new EventJournalOptions { MaxExecuteAttempts = 0 });

        Assert.Equal(2, result.Failures?.Count());
    }

    private static Microsoft.Extensions.Options.ValidateOptionsResult Validate(EventJournalOptions options) =>
        new EventJournalOptionsValidator().Validate(name: null, options);
}
