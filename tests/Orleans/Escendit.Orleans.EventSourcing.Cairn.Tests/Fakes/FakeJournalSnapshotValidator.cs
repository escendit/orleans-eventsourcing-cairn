// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Tests.Fakes;

using Escendit.Orleans.EventSourcing.Cairn.Journal;

/// <summary>
/// A snapshot validator that answers each call with the next outcome it was given, findings or an error, and repeats
/// the last one. It records the aggregate types of every call.
/// </summary>
internal sealed class FakeJournalSnapshotValidator : IJournalSnapshotValidator
{
    private readonly Queue<Func<Task<IReadOnlyList<JournalValidationFinding>>>> _outcomes = new();

    /// <summary>
    /// Gets the aggregate types of every call, in order.
    /// </summary>
    /// <value>The calls.</value>
    public List<IReadOnlyList<string>> Calls { get; } = [];

    /// <summary>
    /// Adds an outcome that returns findings.
    /// </summary>
    /// <param name="findings">The findings.</param>
    /// <returns>The same validator, for chaining.</returns>
    public FakeJournalSnapshotValidator Returns(params JournalValidationFinding[] findings)
    {
        _outcomes.Enqueue(() => Task.FromResult<IReadOnlyList<JournalValidationFinding>>(findings));
        return this;
    }

    /// <summary>
    /// Adds an outcome that throws.
    /// </summary>
    /// <param name="exception">The error.</param>
    /// <returns>The same validator, for chaining.</returns>
    public FakeJournalSnapshotValidator Throws(Exception exception)
    {
        _outcomes.Enqueue(() => Task.FromException<IReadOnlyList<JournalValidationFinding>>(exception));
        return this;
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<JournalValidationFinding>> ValidateSnapshotsAsync(
        IReadOnlyList<string> aggregateTypes,
        CancellationToken cancellationToken)
    {
        Calls.Add([.. aggregateTypes]);
        var outcome = _outcomes.Count > 1 ? _outcomes.Dequeue() : _outcomes.Peek();
        return outcome();
    }
}
