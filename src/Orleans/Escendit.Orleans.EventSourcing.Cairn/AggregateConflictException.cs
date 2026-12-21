// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn;

using global::Orleans;

/// <summary>
/// Thrown when a command lost a conflict on every attempt: each time it ran, another writer had appended to the
/// aggregate first. Nothing of the command was stored.
/// </summary>
/// <remarks>
/// The number of attempts is set with <see cref="EventJournalOptions.MaxExecuteAttempts"/>. The command can be sent
/// again: it will run on the state it finds then.
/// </remarks>
[GenerateSerializer]
[Alias("cairn.aggregate-conflict")]
public sealed class AggregateConflictException : Exception
{
    /// <summary>
    /// Initializes a new instance of the <see cref="AggregateConflictException"/> class.
    /// </summary>
    public AggregateConflictException()
        : base("The command lost a conflict on every attempt.")
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="AggregateConflictException"/> class.
    /// </summary>
    /// <param name="attempts">The number of times the command ran, and lost a conflict.</param>
    public AggregateConflictException(int attempts)
        : base($"The command lost a conflict on each of its {attempts} attempt(s): another writer appended to the "
            + "aggregate first every time. Nothing of the command was stored.")
    {
        Attempts = attempts;
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="AggregateConflictException"/> class.
    /// </summary>
    /// <param name="message">The message.</param>
    public AggregateConflictException(string message)
        : base(message)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="AggregateConflictException"/> class.
    /// </summary>
    /// <param name="message">The message.</param>
    /// <param name="innerException">The exception that caused this one.</param>
    public AggregateConflictException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    /// <summary>
    /// Gets the number of times the command ran, and lost a conflict.
    /// </summary>
    /// <value>The number of attempts, or 0 when it isn't known.</value>
    [Id(0)]
    public int Attempts { get; private set; }
}
