// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Relay.Tests;

using Escendit.Orleans.EventSourcing.Cairn.Relay.Strategies;
using Xunit;

/// <summary>
/// Tests which relay options are accepted.
/// </summary>
public class JournalRelayOptionsValidatorTests
{
    // Every interval option, each set to the longest wait before one is set beyond it.
    private static readonly string[] Intervals =
    [
        nameof(JournalRelayOptions.PublishRetryInitialDelay),
        nameof(JournalRelayOptions.PublishRetryMaxDelay),
        nameof(JournalRelayOptions.ClaimInterval),
        nameof(JournalRelayOptions.ValidationRetryInterval),
    ];

    /// <summary>
    /// The defaults are valid: retries after 1 second up to 1 minute, a claim cycle every 10 seconds, startup checks
    /// again after 30 seconds, any ordering, and a lag
    /// threshold of 5 minutes.
    /// </summary>
    [Fact]
    public void GivenDefaultOptionsWhenValidatingThenSucceeds()
    {
        var options = new JournalRelayOptions();

        var result = new JournalRelayOptionsValidator().Validate(name: null, options);

        Assert.True(result.Succeeded, result.FailureMessage);
        Assert.Equal(TimeSpan.FromSeconds(1), options.PublishRetryInitialDelay);
        Assert.Equal(TimeSpan.FromMinutes(1), options.PublishRetryMaxDelay);
        Assert.Equal(TimeSpan.FromSeconds(10), options.ClaimInterval);
        Assert.Equal(TimeSpan.FromSeconds(30), options.ValidationRetryInterval);
        Assert.Null(options.RequiredOrdering);
        Assert.Equal(TimeSpan.FromMinutes(5), options.LagThreshold);
    }

    /// <summary>
    /// A lag threshold of zero or less is rejected, naming the option; none turns the lag check off.
    /// </summary>
    /// <param name="seconds">The threshold in seconds, or <see langword="null"/> for none.</param>
    /// <param name="expected">Whether it's accepted.</param>
    [Theory]
    [InlineData(null, true)]
    [InlineData(1, true)]
    [InlineData(0, false)]
    [InlineData(-1, false)]
    public void GivenLagThresholdWhenValidatingThenAcceptsOnlyMoreThanZero(int? seconds, bool expected)
    {
        var options = new JournalRelayOptions { LagThreshold = seconds is { } value ? TimeSpan.FromSeconds(value) : null };

        var result = new JournalRelayOptionsValidator().Validate(name: null, options);

        Assert.Equal(expected, result.Succeeded);
        if (!expected)
        {
            Assert.Contains(nameof(JournalRelayOptions.LagThreshold), result.FailureMessage, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// An interval of zero or less is rejected, naming the option.
    /// </summary>
    /// <param name="option">The option.</param>
    [Theory]
    [InlineData(nameof(JournalRelayOptions.PublishRetryInitialDelay))]
    [InlineData(nameof(JournalRelayOptions.PublishRetryMaxDelay))]
    [InlineData(nameof(JournalRelayOptions.ClaimInterval))]
    [InlineData(nameof(JournalRelayOptions.ValidationRetryInterval))]
    public void GivenIntervalOfZeroWhenValidatingThenFailsNamingIt(string option)
    {
        var options = new JournalRelayOptions();
        typeof(JournalRelayOptions).GetProperty(option)!.SetValue(options, TimeSpan.Zero);

        var result = new JournalRelayOptionsValidator().Validate(name: null, options);

        Assert.True(result.Failed);
        Assert.Contains($"{option} ", result.FailureMessage, StringComparison.Ordinal);
    }

    /// <summary>
    /// An interval is at most the longest wait <see cref="Task.Delay(TimeSpan, TimeProvider, CancellationToken)"/>
    /// takes, <see cref="uint.MaxValue"/> − 1 milliseconds: that much is accepted, a millisecond more is rejected,
    /// naming the option, rather than fail when the relay first waits that long.
    /// </summary>
    /// <param name="option">The option.</param>
    [Theory]
    [InlineData(nameof(JournalRelayOptions.PublishRetryInitialDelay))]
    [InlineData(nameof(JournalRelayOptions.PublishRetryMaxDelay))]
    [InlineData(nameof(JournalRelayOptions.ClaimInterval))]
    [InlineData(nameof(JournalRelayOptions.ValidationRetryInterval))]
    public void GivenIntervalBeyondTheLongestWaitWhenValidatingThenFailsNamingIt(string option)
    {
        var longest = TimeSpan.FromMilliseconds(uint.MaxValue - 1);
        var options = new JournalRelayOptions();
        foreach (var property in Intervals)
        {
            typeof(JournalRelayOptions).GetProperty(property)!.SetValue(options, longest);
        }

        var accepted = new JournalRelayOptionsValidator().Validate(name: null, options);
        typeof(JournalRelayOptions).GetProperty(option)!.SetValue(options, longest + TimeSpan.FromMilliseconds(1));
        var rejected = new JournalRelayOptionsValidator().Validate(name: null, options);

        Assert.True(accepted.Succeeded);
        Assert.True(rejected.Failed);
        Assert.Contains($"{option} '{longest + TimeSpan.FromMilliseconds(1)}' must be at most", rejected.FailureMessage, StringComparison.Ordinal);
    }

    /// <summary>
    /// The longest retry delay can't be shorter than the first.
    /// </summary>
    [Fact]
    public void GivenMaxRetryDelayBelowTheFirstWhenValidatingThenFails()
    {
        var options = new JournalRelayOptions
        {
            PublishRetryInitialDelay = TimeSpan.FromSeconds(5),
            PublishRetryMaxDelay = TimeSpan.FromSeconds(4),
        };

        var result = new JournalRelayOptionsValidator().Validate(name: null, options);

        Assert.True(result.Failed);
        Assert.Contains(nameof(JournalRelayOptions.PublishRetryMaxDelay), result.FailureMessage, StringComparison.Ordinal);
    }

    /// <summary>
    /// A required ordering that isn't one of <see cref="RelayOrdering"/> is rejected.
    /// </summary>
    [Fact]
    public void GivenUndefinedOrderingWhenValidatingThenFails()
    {
        var options = new JournalRelayOptions { RequiredOrdering = (RelayOrdering)7 };

        var result = new JournalRelayOptionsValidator().Validate(name: null, options);

        Assert.True(result.Failed);
        Assert.Contains(nameof(JournalRelayOptions.RequiredOrdering), result.FailureMessage, StringComparison.Ordinal);
    }
}
