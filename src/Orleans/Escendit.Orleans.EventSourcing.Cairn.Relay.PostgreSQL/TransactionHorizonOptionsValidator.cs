// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Relay.PostgreSQL;

using Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Journal;
using Escendit.Orleans.EventSourcing.Cairn.Relay.Strategies;
using Microsoft.Extensions.Options;

/// <summary>
/// Validates <see cref="TransactionHorizonOptions"/>: each aggregate type gives a valid table name, the batch size is
/// from 1 to 10,000, every interval is more than zero and at most <see cref="MaxInterval"/>, and the longest poll
/// delay is at least the first, and the privilege check is one of its values.
/// </summary>
internal sealed class TransactionHorizonOptionsValidator : IValidateOptions<TransactionHorizonOptions>
{
    /// <summary>
    /// The largest batch size.
    /// </summary>
    public const int MaxBatchSize = 10_000;

    /// <summary>
    /// The longest interval: the longest wait <see cref="Task.Delay(TimeSpan, TimeProvider, CancellationToken)"/>
    /// takes, <see cref="uint.MaxValue"/> − 1 milliseconds, about 49.7 days.
    /// </summary>
    public static readonly TimeSpan MaxInterval = TimeSpan.FromMilliseconds(uint.MaxValue - 1);

    /// <inheritdoc />
    public ValidateOptionsResult Validate(string? name, TransactionHorizonOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        List<string> failures = [];
        if (options.AggregateTypes is null)
        {
            failures.Add($"{nameof(TransactionHorizonOptions.AggregateTypes)} must not be null; leave it empty for every type.");
        }
        else
        {
            foreach (var aggregateType in options.AggregateTypes)
            {
                try
                {
                    JournalTableName.FromAggregateType(aggregateType);
                }
                catch (ArgumentException exception)
                {
                    failures.Add($"{nameof(TransactionHorizonOptions.AggregateTypes)}: {exception.Message}");
                }
            }
        }

        if (options.BatchSize is < 1 or > MaxBatchSize)
        {
            failures.Add(
                $"{nameof(TransactionHorizonOptions.BatchSize)} '{options.BatchSize}' must be from 1 to {MaxBatchSize}.");
        }

        if (!Enum.IsDefined(options.PrivilegeCheck))
        {
            failures.Add(
                $"{nameof(TransactionHorizonOptions.PrivilegeCheck)} '{options.PrivilegeCheck}' must be one of "
                + $"{string.Join(", ", Enum.GetNames<RelayPrivilegeCheck>())}.");
        }

        Interval(failures, nameof(TransactionHorizonOptions.PollMinDelay), options.PollMinDelay);
        Interval(failures, nameof(TransactionHorizonOptions.PollMaxDelay), options.PollMaxDelay);
        Interval(failures, nameof(TransactionHorizonOptions.LockCheckInterval), options.LockCheckInterval);
        if (options.PollMaxDelay < options.PollMinDelay)
        {
            failures.Add(
                $"{nameof(TransactionHorizonOptions.PollMaxDelay)} '{options.PollMaxDelay}' must be at least "
                + $"{nameof(TransactionHorizonOptions.PollMinDelay)} '{options.PollMinDelay}'.");
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }

    // More than zero, and no longer than Task.Delay waits, so the relay never fails on its first wait that long.
    private static void Interval(List<string> failures, string option, TimeSpan value)
    {
        if (value <= TimeSpan.Zero)
        {
            failures.Add($"{option} '{value}' must be more than zero.");
        }
        else if (value > MaxInterval)
        {
            failures.Add($"{option} '{value}' must be at most {MaxInterval}, the longest a wait can be.");
        }
    }
}
