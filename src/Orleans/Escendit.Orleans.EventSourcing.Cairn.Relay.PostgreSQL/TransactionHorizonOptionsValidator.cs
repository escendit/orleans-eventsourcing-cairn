// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Relay.PostgreSQL;

using Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Journal;
using Microsoft.Extensions.Options;

/// <summary>
/// Validates <see cref="TransactionHorizonOptions"/>: each aggregate type gives a valid table name, the batch size is
/// from 1 to 10,000, every interval is more than zero, and the longest poll delay is at least the first.
/// </summary>
internal sealed class TransactionHorizonOptionsValidator : IValidateOptions<TransactionHorizonOptions>
{
    /// <summary>
    /// The largest batch size.
    /// </summary>
    public const int MaxBatchSize = 10_000;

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

        Positive(failures, nameof(TransactionHorizonOptions.PollMinDelay), options.PollMinDelay);
        Positive(failures, nameof(TransactionHorizonOptions.PollMaxDelay), options.PollMaxDelay);
        Positive(failures, nameof(TransactionHorizonOptions.LockCheckInterval), options.LockCheckInterval);
        if (options.PollMaxDelay < options.PollMinDelay)
        {
            failures.Add(
                $"{nameof(TransactionHorizonOptions.PollMaxDelay)} '{options.PollMaxDelay}' must be at least "
                + $"{nameof(TransactionHorizonOptions.PollMinDelay)} '{options.PollMinDelay}'.");
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }

    private static void Positive(List<string> failures, string option, TimeSpan value)
    {
        if (value <= TimeSpan.Zero)
        {
            failures.Add($"{option} '{value}' must be more than zero.");
        }
    }
}
