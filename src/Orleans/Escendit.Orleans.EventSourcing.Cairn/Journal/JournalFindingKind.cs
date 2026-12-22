// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Journal;

/// <summary>
/// The kinds of problem an <see cref="IJournalValidator"/> reports.
/// </summary>
public enum JournalFindingKind
{
    /// <summary>
    /// Something the store needs is missing: a table, a catalog row, a column, a right such as <c>INSERT</c>, or a
    /// recent enough schema. The store would fail on it.
    /// </summary>
    Missing,

    /// <summary>
    /// The role has more rights than the store needs, such as <c>UPDATE</c>, <c>DELETE</c>, ownership, or superuser.
    /// The store works, but the journal's events could be changed or lost through it.
    /// </summary>
    ExcessPrivilege,

    /// <summary>
    /// The journal has an aggregate type this build doesn't register. The store works.
    /// </summary>
    UnknownAggregate,
}
