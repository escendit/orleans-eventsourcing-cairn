// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn;

/// <summary>
/// The silo-wide options of the event journal, set with <c>AddEventJournal</c> and validated when the silo starts.
/// </summary>
public sealed class EventJournalOptions
{
    /// <summary>
    /// The default for <see cref="MaxExecuteAttempts"/>.
    /// </summary>
    public const int DefaultMaxExecuteAttempts = 3;

    /// <summary>
    /// Gets or sets the CloudEvent <c>source</c> of every event the silo's aggregates raise: the context they happen
    /// in, such as <c>/sales/order-service</c> or <c>urn:example:sales</c>.
    /// </summary>
    /// <value>A URI-reference with no white space. Required.</value>
    public string Source { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the most times a command runs: once, and again after each conflict it loses, on the reloaded
    /// state. When every attempt loses, the command throws <see cref="AggregateConflictException"/>.
    /// </summary>
    /// <value>From 1. The default is <see cref="DefaultMaxExecuteAttempts"/>.</value>
    public int MaxExecuteAttempts { get; set; } = DefaultMaxExecuteAttempts;
}
