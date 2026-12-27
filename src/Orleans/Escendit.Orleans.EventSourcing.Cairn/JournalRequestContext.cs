// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn;

using Escendit.Orleans.EventSourcing.Cairn.Journal;
using global::Orleans.Runtime;

/// <summary>
/// The <see cref="RequestContext"/> keys a journal aggregate reads when it raises events: the actor, the source, the
/// correlation and causation ids, and the trace context.
/// </summary>
/// <remarks>
/// <para>
/// Set them on the caller's side, before calling the grain; Orleans carries them with the call. The actor is
/// required: a command called without one is rejected, so no stored event has an invented actor.
/// </para>
/// <para>
/// The trace context is what Orleans' activity propagation (<c>AddActivityPropagation</c>) sets. Without it, events
/// are stored without one. It's optional, so a value that can't be stored is dropped instead of failing the command:
/// a trace parent that isn't a string, or holds white space, a NUL, or a lone surrogate, drops the trace state too.
/// </para>
/// </remarks>
public static class JournalRequestContext
{
    /// <summary>
    /// The key of the actor's type, stored as the CloudEvent <c>authtype</c>: a string with no white space, such as
    /// <c>app_user</c> or <c>service_account</c>. Required.
    /// </summary>
    public const string AuthType = "cairn.authtype";

    /// <summary>
    /// The key of the actor's id, stored as the CloudEvent <c>authid</c>: a string that isn't blank. Required.
    /// </summary>
    public const string AuthId = "cairn.authid";

    /// <summary>
    /// The key of the CloudEvent <c>source</c> of the call's events: a URI-reference with no white space, such as
    /// <c>/sales/import</c>. Optional: without it, an event's source is the silo's
    /// <see cref="EventJournalOptions.Source"/>. A value that isn't a string, or can't be stored, fails the command.
    /// </summary>
    public const string Source = "cairn.source";

    /// <summary>
    /// The key of the correlation id: a <see cref="Guid"/>, or a string that holds one. Optional.
    /// </summary>
    public const string CorrelationId = "cairn.correlationid";

    /// <summary>
    /// The key of the causation id: a <see cref="Guid"/>, or a string that holds one. Optional.
    /// </summary>
    public const string CausationId = "cairn.causationid";

    /// <summary>
    /// The key of the W3C trace parent, as Orleans' activity propagation sets it. Optional; dropped, with the trace
    /// state, if it can't be stored.
    /// </summary>
    public const string TraceParent = "traceparent";

    /// <summary>
    /// The key of the W3C trace state, as Orleans' activity propagation sets it. Optional; dropped if it can't be
    /// stored.
    /// </summary>
    public const string TraceState = "tracestate";

    /// <summary>
    /// Sets the actor of the calls made from here on, in the current <see cref="RequestContext"/>.
    /// </summary>
    /// <param name="authType">The kind of actor, such as <c>app_user</c>: no white space.</param>
    /// <param name="authId">The actor's id: not blank.</param>
    /// <exception cref="ArgumentException">A value is blank, or holds something the journal can't store.</exception>
    public static void SetActor(string authType, string authId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(authType);
        ArgumentException.ThrowIfNullOrWhiteSpace(authId);
        if (JournalEventGuard.FindTextAttributeProblem(authType, JournalEventGuard.TextRule.NoWhiteSpace) is { } authTypeProblem)
        {
            throw new ArgumentException($"The actor's type {authTypeProblem}.", nameof(authType));
        }

        if (JournalEventGuard.FindTextAttributeProblem(authId, JournalEventGuard.TextRule.NotBlank) is { } authIdProblem)
        {
            throw new ArgumentException($"The actor's id {authIdProblem}.", nameof(authId));
        }

        RequestContext.Set(AuthType, authType);
        RequestContext.Set(AuthId, authId);
    }

    /// <summary>
    /// Sets the CloudEvent <c>source</c> of the events of the calls made from here on, in the current
    /// <see cref="RequestContext"/>, in place of the silo's <see cref="EventJournalOptions.Source"/>.
    /// </summary>
    /// <param name="source">The source, such as <c>/sales/import</c>: a URI-reference with no white space.</param>
    /// <exception cref="ArgumentException">The source is blank, or holds something the journal can't store.</exception>
    public static void SetSource(string source)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(source);
        if (JournalEventGuard.FindSourceProblem(source) is { } problem)
        {
            throw new ArgumentException($"The source {problem}.", nameof(source));
        }

        RequestContext.Set(Source, source);
    }
}
