// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Journal;

/// <summary>
/// Identifies one aggregate's events in the journal: its aggregate type, which names the journal table, and the
/// organization and aggregate id, which make up its grain key <c>&lt;organization&gt;/&lt;aggregate-id&gt;</c>.
/// </summary>
/// <remarks>
/// The organization and the aggregate id are UTF-8 text in any script, not ASCII only. Each must not be empty or white
/// space, must be at most 256 bytes long in UTF-8, and must not hold a NUL or a lone surrogate. The organization must
/// not hold a <c>/</c>; the aggregate id may.
/// </remarks>
/// <param name="AggregateType">The aggregate type, such as <c>sales.order</c>.</param>
/// <param name="Organization">The organization, such as <c>org-01</c>.</param>
/// <param name="AggregateId">The aggregate id within the organization.</param>
public readonly record struct JournalStreamId(string AggregateType, string Organization, string AggregateId);
