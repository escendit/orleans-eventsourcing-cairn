// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Relay.PostgreSQL.Tests;

using Escendit.Orleans.EventSourcing.Cairn.Relay.Strategies;
using Xunit;

/// <summary>
/// Tests which transaction horizon options are accepted.
/// </summary>
public class TransactionHorizonOptionsValidatorTests
{
    // Every interval option, each set to the longest wait before one is set beyond it.
    private static readonly string[] Intervals =
    [
        nameof(TransactionHorizonOptions.PollMinDelay),
        nameof(TransactionHorizonOptions.PollMaxDelay),
        nameof(TransactionHorizonOptions.LockCheckInterval),
    ];

    /// <summary>
    /// The defaults are valid: every catalogued type, 100 events a batch, polls from 100 milliseconds to 5 seconds,
    /// a lock check every 10 seconds, and a
    /// warning for rights beyond what the relay needs.
    /// </summary>
    [Fact]
    public void GivenDefaultOptionsWhenValidatingThenSucceeds()
    {
        var options = new TransactionHorizonOptions();

        var result = new TransactionHorizonOptionsValidator().Validate(name: null, options);

        Assert.True(result.Succeeded, result.FailureMessage);
        Assert.Empty(options.AggregateTypes);
        Assert.Equal(100, options.BatchSize);
        Assert.Equal(TimeSpan.FromMilliseconds(100), options.PollMinDelay);
        Assert.Equal(TimeSpan.FromSeconds(5), options.PollMaxDelay);
        Assert.Equal(TimeSpan.FromSeconds(10), options.LockCheckInterval);
        Assert.Equal(RelayPrivilegeCheck.Warn, options.PrivilegeCheck);
    }

    /// <summary>
    /// A privilege check that isn't one of <see cref="RelayPrivilegeCheck"/>'s values is rejected, rather than read as
    /// <see cref="RelayPrivilegeCheck.Off"/>.
    /// </summary>
    [Fact]
    public void GivenUndefinedPrivilegeCheckWhenValidatingThenFailsNamingIt()
    {
        var options = new TransactionHorizonOptions { PrivilegeCheck = (RelayPrivilegeCheck)7 };

        var result = new TransactionHorizonOptionsValidator().Validate(name: null, options);

        Assert.True(result.Failed);
        Assert.Contains(nameof(TransactionHorizonOptions.PrivilegeCheck), result.FailureMessage, StringComparison.Ordinal);
    }

    /// <summary>
    /// A listed aggregate type whose table name breaks the rules is rejected.
    /// </summary>
    [Fact]
    public void GivenInvalidAggregateTypeWhenValidatingThenFails()
    {
        var options = new TransactionHorizonOptions { AggregateTypes = ["sales.order", "Sales.Invoice"] };

        var result = new TransactionHorizonOptionsValidator().Validate(name: null, options);

        Assert.True(result.Failed);
        Assert.Contains("Sales.Invoice", result.FailureMessage, StringComparison.Ordinal);
    }

    /// <summary>
    /// A batch size outside 1 to 10,000 is rejected.
    /// </summary>
    /// <param name="batchSize">The batch size.</param>
    /// <param name="expected">Whether it's accepted.</param>
    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(10_000, true)]
    [InlineData(10_001, false)]
    public void GivenBatchSizeWhenValidatingThenAcceptsOneToTenThousand(int batchSize, bool expected)
    {
        var options = new TransactionHorizonOptions { BatchSize = batchSize };

        var result = new TransactionHorizonOptionsValidator().Validate(name: null, options);

        Assert.Equal(expected, result.Succeeded);
    }

    /// <summary>
    /// An interval of zero is rejected, naming the option.
    /// </summary>
    /// <param name="option">The option.</param>
    [Theory]
    [InlineData(nameof(TransactionHorizonOptions.PollMinDelay))]
    [InlineData(nameof(TransactionHorizonOptions.PollMaxDelay))]
    [InlineData(nameof(TransactionHorizonOptions.LockCheckInterval))]
    public void GivenIntervalOfZeroWhenValidatingThenFailsNamingIt(string option)
    {
        var options = new TransactionHorizonOptions();
        typeof(TransactionHorizonOptions).GetProperty(option)!.SetValue(options, TimeSpan.Zero);

        var result = new TransactionHorizonOptionsValidator().Validate(name: null, options);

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
    [InlineData(nameof(TransactionHorizonOptions.PollMinDelay))]
    [InlineData(nameof(TransactionHorizonOptions.PollMaxDelay))]
    [InlineData(nameof(TransactionHorizonOptions.LockCheckInterval))]
    public void GivenIntervalBeyondTheLongestWaitWhenValidatingThenFailsNamingIt(string option)
    {
        var longest = TimeSpan.FromMilliseconds(uint.MaxValue - 1);
        var options = new TransactionHorizonOptions();
        foreach (var property in Intervals)
        {
            typeof(TransactionHorizonOptions).GetProperty(property)!.SetValue(options, longest);
        }

        var accepted = new TransactionHorizonOptionsValidator().Validate(name: null, options);
        typeof(TransactionHorizonOptions).GetProperty(option)!.SetValue(options, longest + TimeSpan.FromMilliseconds(1));
        var rejected = new TransactionHorizonOptionsValidator().Validate(name: null, options);

        Assert.True(accepted.Succeeded);
        Assert.True(rejected.Failed);
        Assert.Contains($"{option} '{longest + TimeSpan.FromMilliseconds(1)}' must be at most", rejected.FailureMessage, StringComparison.Ordinal);
    }

    /// <summary>
    /// The longest poll delay can't be shorter than the first.
    /// </summary>
    [Fact]
    public void GivenMaxPollDelayBelowTheFirstWhenValidatingThenFails()
    {
        var options = new TransactionHorizonOptions
        {
            PollMinDelay = TimeSpan.FromSeconds(2),
            PollMaxDelay = TimeSpan.FromSeconds(1),
        };

        var result = new TransactionHorizonOptionsValidator().Validate(name: null, options);

        Assert.True(result.Failed);
        Assert.Contains(nameof(TransactionHorizonOptions.PollMaxDelay), result.FailureMessage, StringComparison.Ordinal);
    }
}
