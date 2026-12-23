// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn;

using Escendit.Orleans.EventSourcing.Cairn.Journal;
using Microsoft.Extensions.Options;

/// <summary>
/// Validates <see cref="EventJournalOptions"/> when the silo starts, reporting every problem at once.
/// </summary>
internal sealed class EventJournalOptionsValidator : IValidateOptions<EventJournalOptions>
{
    /// <inheritdoc />
    public ValidateOptionsResult Validate(string? name, EventJournalOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        List<string> failures = [];
        if (FindSourceProblem(options.Source) is { } sourceProblem)
        {
            failures.Add($"{nameof(EventJournalOptions.Source)} {sourceProblem}.");
        }

        if (options.MaxExecuteAttempts < 1)
        {
            failures.Add(
                $"{nameof(EventJournalOptions.MaxExecuteAttempts)} must be at least 1, not {options.MaxExecuteAttempts}.");
        }

        if (!Enum.IsDefined(options.PrivilegeCheck))
        {
            failures.Add(
                $"{nameof(EventJournalOptions.PrivilegeCheck)} must be Off, Warn, or Fail, not {options.PrivilegeCheck}.");
        }

        if (options.StartupRetryTimeout < TimeSpan.Zero)
        {
            failures.Add(
                $"{nameof(EventJournalOptions.StartupRetryTimeout)} must be zero or more, not "
                + $"{options.StartupRetryTimeout}.");
        }

        if (options.SnapshotQueueCapacity < 1)
        {
            failures.Add(
                $"{nameof(EventJournalOptions.SnapshotQueueCapacity)} must be at least 1, not "
                + $"{options.SnapshotQueueCapacity}.");
        }

        if (options.SnapshotWriters < 1)
        {
            failures.Add(
                $"{nameof(EventJournalOptions.SnapshotWriters)} must be at least 1, not {options.SnapshotWriters}.");
        }

        if (options.SnapshotDrainTimeout < TimeSpan.Zero)
        {
            failures.Add(
                $"{nameof(EventJournalOptions.SnapshotDrainTimeout)} must be zero or more, not "
                + $"{options.SnapshotDrainTimeout}.");
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }

    // The source is stored as the CloudEvent source of every event, which the journal store checks the same way.
    private static string? FindSourceProblem(string? source)
    {
        if (string.IsNullOrWhiteSpace(source))
        {
            return "is required: the CloudEvent source of the silo's events, such as /sales/order-service";
        }

        if (JournalEventGuard.FindTextAttributeProblem(source, JournalEventGuard.TextRule.NoWhiteSpace) is { } problem)
        {
            return problem;
        }

        return Uri.TryCreate(source, UriKind.RelativeOrAbsolute, out _)
            ? null
            : $"'{source}' isn't a URI-reference";
    }
}
