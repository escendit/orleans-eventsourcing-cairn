// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Hosting;

/// <summary>
/// The outcome of the journal validation at startup, which the health check reports.
/// </summary>
internal sealed class JournalValidationState
{
    private volatile JournalValidationResult _current = new(JournalValidationStatus.Pending, []);

    /// <summary>
    /// Gets the latest outcome.
    /// </summary>
    /// <value>Pending until the validation has run.</value>
    public JournalValidationResult Current => _current;

    /// <summary>
    /// Records that the journal can serve the silo.
    /// </summary>
    /// <param name="warnings">What was found that doesn't stop the silo.</param>
    public void Pass(IReadOnlyList<string> warnings) =>
        _current = new(JournalValidationStatus.Passed, warnings);

    /// <summary>
    /// Records that the journal can't serve the silo.
    /// </summary>
    /// <param name="problems">What stops the silo.</param>
    public void Fail(IReadOnlyList<string> problems) =>
        _current = new(JournalValidationStatus.Failed, problems);
}
