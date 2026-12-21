// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Tests.Events.Checked;

/// <summary>
/// An event base type without <see cref="IJournalEvent"/>, so its grain is rejected at startup.
/// </summary>
public abstract record UnmarkedEvent;
