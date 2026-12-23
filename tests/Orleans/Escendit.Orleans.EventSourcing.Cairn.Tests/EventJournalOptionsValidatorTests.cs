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
    /// The startup checks warn on excess rights, and retry an unavailable journal for a minute, by default.
    /// </summary>
    [Fact]
    public void GivenNewOptionsWhenReadingTheStartupDefaultsThenWarnAndRetryForAMinute()
    {
        var options = new EventJournalOptions();

        Assert.Equal(JournalPrivilegeCheck.Warn, options.PrivilegeCheck);
        Assert.Equal(TimeSpan.FromMinutes(1), options.StartupRetryTimeout);
        Assert.False(Validate(new EventJournalOptions { Source = "/sales" }).Failed);
    }

    /// <summary>
    /// A privilege check that isn't one of the defined values is rejected.
    /// </summary>
    /// <param name="value">The value.</param>
    [Theory]
    [InlineData(-1)]
    [InlineData(3)]
    public void GivenUndefinedPrivilegeCheckWhenValidatingThenFailsNamingIt(int value)
    {
        var result = Validate(new EventJournalOptions { Source = "/sales", PrivilegeCheck = (JournalPrivilegeCheck)value });

        Assert.True(result.Failed);
        Assert.Contains(nameof(EventJournalOptions.PrivilegeCheck), result.FailureMessage, StringComparison.Ordinal);
    }

    /// <summary>
    /// The retry timeout can be zero, to try once, but not negative.
    /// </summary>
    [Fact]
    public void GivenNegativeRetryTimeoutWhenValidatingThenFailsNamingIt()
    {
        var result = Validate(new EventJournalOptions { Source = "/sales", StartupRetryTimeout = TimeSpan.FromTicks(-1) });

        Assert.True(result.Failed);
        Assert.Contains(nameof(EventJournalOptions.StartupRetryTimeout), result.FailureMessage, StringComparison.Ordinal);
        Assert.False(Validate(new EventJournalOptions { Source = "/sales", StartupRetryTimeout = TimeSpan.Zero }).Failed);
    }

    /// <summary>
    /// The queue of background snapshot writes holds 1,024 writes, drained by 2 writers, for up to 5 seconds when the
    /// silo stops, unless set.
    /// </summary>
    [Fact]
    public void GivenNewOptionsWhenReadingTheSnapshotDefaultsThenQueue1024WithTwoWritersAndDrainFor5Seconds()
    {
        var options = new EventJournalOptions();

        Assert.Equal(
            (1_024, 2, TimeSpan.FromSeconds(5)),
            (options.SnapshotQueueCapacity, options.SnapshotWriters, options.SnapshotDrainTimeout));
        Assert.Equal(
            (EventJournalOptions.DefaultSnapshotQueueCapacity, EventJournalOptions.DefaultSnapshotWriters),
            (options.SnapshotQueueCapacity, options.SnapshotWriters));
        Assert.Equal(EventJournalOptions.DefaultSnapshotDrainTimeout, options.SnapshotDrainTimeout);
    }

    /// <summary>
    /// The queue holds at least one write and has at least one writer, and the drain time is zero or more.
    /// </summary>
    /// <param name="capacity">The queue's capacity.</param>
    /// <param name="writers">The number of writers.</param>
    /// <param name="drainSeconds">The drain time, in seconds.</param>
    /// <param name="option">The option that fails.</param>
    [Theory]
    [InlineData(0, 2, 5, nameof(EventJournalOptions.SnapshotQueueCapacity))]
    [InlineData(1_024, 0, 5, nameof(EventJournalOptions.SnapshotWriters))]
    [InlineData(1_024, 2, -1, nameof(EventJournalOptions.SnapshotDrainTimeout))]
    public void GivenAnInvalidSnapshotOptionWhenValidatingThenFailsNamingIt(
        int capacity,
        int writers,
        int drainSeconds,
        string option)
    {
        var result = Validate(new EventJournalOptions
        {
            Source = "/sales",
            SnapshotQueueCapacity = capacity,
            SnapshotWriters = writers,
            SnapshotDrainTimeout = TimeSpan.FromSeconds(drainSeconds),
        });

        Assert.True(result.Failed);
        Assert.Contains(option, result.FailureMessage, StringComparison.Ordinal);
    }

    /// <summary>
    /// The smallest valid snapshot options are valid: one write, one writer, and no drain.
    /// </summary>
    [Fact]
    public void GivenTheSmallestSnapshotOptionsWhenValidatingThenSucceeds()
    {
        var result = Validate(new EventJournalOptions
        {
            Source = "/sales",
            SnapshotQueueCapacity = 1,
            SnapshotWriters = 1,
            SnapshotDrainTimeout = TimeSpan.Zero,
        });

        Assert.True(result.Succeeded, result.FailureMessage);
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
