// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Journal;

/// <summary>
/// Thrown by an <see cref="IJournalValidator"/> when the journal can't be reached right now, such as when the
/// database is down, starting, or out of connections, so trying again later may succeed.
/// </summary>
public sealed class JournalUnavailableException : Exception
{
    /// <summary>
    /// Initializes a new instance of the <see cref="JournalUnavailableException"/> class.
    /// </summary>
    public JournalUnavailableException()
        : base("The journal can't be reached right now.")
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="JournalUnavailableException"/> class.
    /// </summary>
    /// <param name="message">The message.</param>
    public JournalUnavailableException(string message)
        : base(message)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="JournalUnavailableException"/> class.
    /// </summary>
    /// <param name="message">The message.</param>
    /// <param name="innerException">The error that made the journal unreachable.</param>
    public JournalUnavailableException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
