// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Journal;

/// <summary>
/// Identifies one aggregate's events in the journal: its aggregate type, which names the journal table, and the
/// organization and aggregate id, which make up its grain key <c>&lt;organization&gt;/&lt;aggregate-id&gt;</c>.
/// </summary>
/// <param name="AggregateType">The aggregate type, such as <c>sales.order</c>.</param>
/// <param name="Organization">The organization, such as <c>org-01</c>.</param>
/// <param name="AggregateId">The aggregate id within the organization.</param>
public readonly record struct JournalStreamId(string AggregateType, string Organization, string AggregateId);
