// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Aggregates;

using Escendit.Orleans.EventSourcing.Cairn.Journal;

/// <summary>
/// A journal aggregate's grain key, <c>&lt;organization&gt;/&lt;aggregate-id&gt;</c>, split into its parts.
/// </summary>
/// <param name="Organization">The organization, such as <c>org-01</c>.</param>
/// <param name="AggregateId">The aggregate id within the organization.</param>
internal readonly record struct AggregateKey(string Organization, string AggregateId)
{
    private const string Shape = "'<organization>/<aggregate-id>'";

    /// <summary>
    /// Splits a grain key on its first <c>/</c>: the organization never holds one, the aggregate id may.
    /// </summary>
    /// <remarks>
    /// Each part follows the journal's rules for a key part (see <see cref="JournalStreamId"/>), so a key that's
    /// accepted here is never rejected by the journal store.
    /// </remarks>
    /// <param name="key">The grain key.</param>
    /// <returns>Its parts.</returns>
    /// <exception cref="ArgumentException">
    /// The key has no <c>/</c>, a part is empty or white space, or a part can't be stored.
    /// </exception>
    public static AggregateKey Parse(string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        var separator = key.IndexOf('/', StringComparison.Ordinal);
        if (separator < 0)
        {
            throw new ArgumentException($"The grain key has no organization: it must be {Shape}.", nameof(key));
        }

        var organization = key[..separator];
        var aggregateId = key[(separator + 1)..];
        if (string.IsNullOrWhiteSpace(organization) || string.IsNullOrWhiteSpace(aggregateId))
        {
            throw new ArgumentException(
                $"The grain key's organization and aggregate id must both be set: it must be {Shape}.",
                nameof(key));
        }

        if (JournalEventGuard.FindKeyPartProblem(organization, allowSlash: false) is { } organizationProblem)
        {
            throw new ArgumentException($"The grain key's organization {organizationProblem}.", nameof(key));
        }

        if (JournalEventGuard.FindKeyPartProblem(aggregateId, allowSlash: true) is { } aggregateIdProblem)
        {
            throw new ArgumentException($"The grain key's aggregate id {aggregateIdProblem}.", nameof(key));
        }

        return new AggregateKey(organization, aggregateId);
    }

    /// <summary>
    /// Names the aggregate's stream in the journal.
    /// </summary>
    /// <param name="aggregateType">The aggregate type, such as <c>sales.order</c>.</param>
    /// <returns>The stream.</returns>
    public JournalStreamId ToStream(string aggregateType) => new(aggregateType, Organization, AggregateId);
}
