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
    /// <summary>
    /// The defaults are valid: retries after 1 second up to 1 minute, a claim cycle every 10 seconds, startup checks
    /// again after 30 seconds, and any ordering.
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
