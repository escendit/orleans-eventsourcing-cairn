// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Tests;

using global::Orleans.Runtime;
using Xunit;

/// <summary>
/// Tests how a caller sets the actor and the source of its calls.
/// </summary>
public class JournalRequestContextTests
{
    /// <summary>
    /// Gets actors the journal can't store: a blank part, white space in the type, a NUL, or a lone surrogate.
    /// </summary>
    /// <value>The actor types and ids.</value>
    public static TheoryData<string, string> InvalidActors { get; } = new()
    {
        { string.Empty, "user-01" },
        { "app_user", " " },
        { "app user", "user-01" },
        { "app_user", "user\0" },
        { "app_user\uD800", "user-01" },
    };

    /// <summary>
    /// Gets sources the journal can't store: blank, holding white space, a NUL, or a lone surrogate, or not a
    /// URI-reference.
    /// </summary>
    /// <value>The sources.</value>
    public static TheoryData<string> InvalidSources { get; } =
        [string.Empty, " ", "/sales/import job", "/sales/import\0", "/sales/import\uD800", "http://[bad"];

    /// <summary>
    /// The actor is set in the request context, under the keys a journal aggregate reads.
    /// </summary>
    [Fact]
    public void GivenAnActorWhenSettingThenTheRequestContextHoldsIt()
    {
        try
        {
            JournalRequestContext.SetActor("app_user", "user 01");

            Assert.Equal("app_user", RequestContext.Get(JournalRequestContext.AuthType));
            Assert.Equal("user 01", RequestContext.Get(JournalRequestContext.AuthId));
        }
        finally
        {
            RequestContext.Clear();
        }
    }

    /// <summary>
    /// An actor the journal can't store is rejected, and nothing is set.
    /// </summary>
    /// <param name="authType">The actor type.</param>
    /// <param name="authId">The actor id.</param>
    [Theory]
    [MemberData(nameof(InvalidActors))]
    public void GivenAnInvalidActorWhenSettingThenThrowsAndSetsNothing(string authType, string authId)
    {
        try
        {
            Assert.Throws<ArgumentException>(() => JournalRequestContext.SetActor(authType, authId));

            Assert.Null(RequestContext.Get(JournalRequestContext.AuthType));
            Assert.Null(RequestContext.Get(JournalRequestContext.AuthId));
        }
        finally
        {
            RequestContext.Clear();
        }
    }

    /// <summary>
    /// The source is set in the request context, under the key a journal aggregate reads.
    /// </summary>
    [Fact]
    public void GivenASourceWhenSettingThenTheRequestContextHoldsIt()
    {
        try
        {
            JournalRequestContext.SetSource("/sales/import");

            Assert.Equal("/sales/import", RequestContext.Get(JournalRequestContext.Source));
        }
        finally
        {
            RequestContext.Clear();
        }
    }

    /// <summary>
    /// A source the journal can't store is rejected, and nothing is set.
    /// </summary>
    /// <param name="source">The source.</param>
    [Theory]
    [MemberData(nameof(InvalidSources))]
    public void GivenAnInvalidSourceWhenSettingThenThrowsAndSetsNothing(string source)
    {
        try
        {
            Assert.Throws<ArgumentException>(() => JournalRequestContext.SetSource(source));

            Assert.Null(RequestContext.Get(JournalRequestContext.Source));
        }
        finally
        {
            RequestContext.Clear();
        }
    }
}
