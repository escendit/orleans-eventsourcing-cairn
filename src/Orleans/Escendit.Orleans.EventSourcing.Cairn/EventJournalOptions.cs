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
    /// The default for <see cref="StartupRetryTimeout"/>: one minute.
    /// </summary>
    public static readonly TimeSpan DefaultStartupRetryTimeout = TimeSpan.FromMinutes(1);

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

    /// <summary>
    /// Gets or sets what the silo does when, at startup, the journal store's role has more rights than the store
    /// needs. A missing table, column, or right always stops the silo.
    /// </summary>
    /// <value>A defined value. The default is <see cref="JournalPrivilegeCheck.Warn"/>.</value>
    public JournalPrivilegeCheck PrivilegeCheck { get; set; } = JournalPrivilegeCheck.Warn;

    /// <summary>
    /// Gets or sets how long the silo keeps trying, at startup, to reach a journal that's unavailable, such as a
    /// database that's still starting. It waits 1 second before the second try, and twice as long before each next
    /// one, up to 30 seconds. When the time is up, the silo stops.
    /// </summary>
    /// <value>
    /// Zero or more; zero tries once. The default is <see cref="DefaultStartupRetryTimeout"/>.
    /// </value>
    public TimeSpan StartupRetryTimeout { get; set; } = DefaultStartupRetryTimeout;
}
