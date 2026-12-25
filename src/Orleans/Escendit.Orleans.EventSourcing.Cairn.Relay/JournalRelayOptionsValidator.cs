// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Relay;

using Escendit.Orleans.EventSourcing.Cairn.Relay.Strategies;
using Microsoft.Extensions.Options;

/// <summary>
/// Validates <see cref="JournalRelayOptions"/>: every interval is more than zero and at most
/// <see cref="MaxInterval"/>, the longest retry delay is at least the first, and the required ordering is one of <see cref="RelayOrdering"/>, and the lag threshold, if any, is more than
/// zero.
/// </summary>
internal sealed class JournalRelayOptionsValidator : IValidateOptions<JournalRelayOptions>
{
    /// <summary>
    /// The longest interval: the longest wait <see cref="Task.Delay(TimeSpan, TimeProvider, CancellationToken)"/>
    /// takes, <see cref="uint.MaxValue"/> − 1 milliseconds, about 49.7 days.
    /// </summary>
    public static readonly TimeSpan MaxInterval = TimeSpan.FromMilliseconds(uint.MaxValue - 1);

    /// <inheritdoc />
    public ValidateOptionsResult Validate(string? name, JournalRelayOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        List<string> failures = [];
        Interval(failures, nameof(JournalRelayOptions.PublishRetryInitialDelay), options.PublishRetryInitialDelay);
        Interval(failures, nameof(JournalRelayOptions.PublishRetryMaxDelay), options.PublishRetryMaxDelay);
        Interval(failures, nameof(JournalRelayOptions.ClaimInterval), options.ClaimInterval);
        Interval(failures, nameof(JournalRelayOptions.ValidationRetryInterval), options.ValidationRetryInterval);
        if (options.PublishRetryMaxDelay < options.PublishRetryInitialDelay)
        {
            failures.Add(
                $"{nameof(JournalRelayOptions.PublishRetryMaxDelay)} '{options.PublishRetryMaxDelay}' must be at least "
                + $"{nameof(JournalRelayOptions.PublishRetryInitialDelay)} '{options.PublishRetryInitialDelay}'.");
        }

        if (options.LagThreshold is { } threshold && threshold <= TimeSpan.Zero)
        {
            failures.Add(
                $"{nameof(JournalRelayOptions.LagThreshold)} '{threshold}' must be more than zero, or null not to "
                + "report the lag.");
        }

        if (options.RequiredOrdering is { } ordering && !Enum.IsDefined(ordering))
        {
            failures.Add($"{nameof(JournalRelayOptions.RequiredOrdering)} '{ordering}' isn't a {nameof(RelayOrdering)}.");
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
