// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Tests.Aggregates;

using Escendit.Orleans.EventSourcing.Cairn.Aggregates;
using Xunit;

/// <summary>
/// Tests how a command runs: decided on the current state, raised conditionally, and run again on the reloaded state
/// after a lost conflict, up to a limit.
/// </summary>
public class ConditionalExecutionTests
{
    /// <summary>
    /// A raise that succeeds at once decides once, raises once, and never reloads.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenNoConflictWhenRunningThenDecidesAndRaisesOnce()
    {
        var log = new Log(100, [true]);

        await RunAsync(log, Withdraw(30), maxAttempts: 3);

        Assert.Equal([100], log.Decided);
        Assert.Equal([["withdrawn 30"]], log.Raised);
        Assert.Equal(0, log.Refreshes);
    }

    /// <summary>
    /// After a lost conflict, the command reloads and decides again on the new state, and its new events are raised.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenALostConflictWhenRunningThenReloadsAndDecidesAgainOnTheNewState()
    {
        var log = new Log(100, [false, true], reloadedBalance: 60);

        await RunAsync(log, Withdraw(30), maxAttempts: 3);

        Assert.Equal([100, 60], log.Decided);
        Assert.Equal([["withdrawn 30"], ["withdrawn 30"]], log.Raised);
        Assert.Equal(1, log.Refreshes);
    }

    /// <summary>
    /// After a lost conflict, a command whose rules fail on the reloaded state throws, and raises nothing more.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenALostConflictWhenTheNewStateBreaksTheRuleThenTheRejectionPropagatesAndNothingMoreIsRaised()
    {
        var log = new Log(100, [false, true], reloadedBalance: 20);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => RunAsync(log, Withdraw(50), maxAttempts: 3));

        Assert.Equal("Insufficient balance: 20.", exception.Message);
        Assert.Equal([100, 20], log.Decided);
        Assert.Single(log.Raised);
    }

    /// <summary>
    /// A command that loses every conflict stops at the limit, and the caller sees how many attempts it made.
    /// </summary>
    /// <param name="maxAttempts">The limit.</param>
    /// <returns>A task that completes when the test has run.</returns>
    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public async Task GivenEveryAttemptLosesWhenTheLimitRunsOutThenThrowsAConflictException(int maxAttempts)
    {
        var log = new Log(100, [.. Enumerable.Repeat(false, maxAttempts + 1)], reloadedBalance: 100);

        var exception = await Assert.ThrowsAsync<AggregateConflictException>(
            () => RunAsync(log, Withdraw(30), maxAttempts));

        Assert.Equal(maxAttempts, exception.Attempts);
        Assert.Equal(maxAttempts, log.Raised.Count);
        Assert.Equal(maxAttempts - 1, log.Refreshes);
    }

    /// <summary>
    /// A command that decides on no events raises nothing.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenACommandThatDecidesNothingWhenRunningThenRaisesNothing()
    {
        var log = new Log(100, []);

        await RunAsync(log, _ => [], maxAttempts: 3);

        Assert.Equal([100], log.Decided);
        Assert.Empty(log.Raised);
    }

    /// <summary>
    /// A decision that returns <see langword="null"/> instead of its events is a programming error.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenACommandThatReturnsNullWhenRunningThenThrows()
    {
        var log = new Log(100, []);

        await Assert.ThrowsAsync<InvalidOperationException>(() => RunAsync(log, _ => null!, maxAttempts: 3));

        Assert.Empty(log.Raised);
    }

    private static Func<int, string[]> Withdraw(int amount) =>
        balance => balance < amount
            ? throw new InvalidOperationException($"Insufficient balance: {balance}.")
            : [$"withdrawn {amount}"];

    private static Task RunAsync(Log log, Func<int, string[]> decide, int maxAttempts) =>
        ConditionalExecution.RunAsync<int, string, string>(
            () => log.Balance,
            balance =>
            {
                log.Decided.Add(balance);
                return decide(balance);
            },
            events => [.. events],
            log.RaiseAsync,
            log.RefreshAsync,
            maxAttempts);

    // A stand-in for the grain: its state, the outcome of each raise, and what happened.
    private sealed class Log(int balance, bool[] raiseResults, int reloadedBalance = 0)
    {
        public int Balance { get; private set; } = balance;

        public List<int> Decided { get; } = [];

        public List<IReadOnlyList<string>> Raised { get; } = [];

        public int Refreshes { get; private set; }

        public Task<bool> RaiseAsync(IReadOnlyList<string> events)
        {
            Raised.Add(events);
            return Task.FromResult(raiseResults[Raised.Count - 1]);
        }

        public Task RefreshAsync()
        {
            Refreshes++;
            Balance = reloadedBalance;
            return Task.CompletedTask;
        }
    }
}
