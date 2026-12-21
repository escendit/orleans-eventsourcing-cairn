// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Tests.Events.Checked;

using global::Orleans;

/// <summary>
/// A grain with an aggregate type that isn't a journaled grain.
/// </summary>
[Aggregate("sales.note")]
public sealed class NotJournaledGrain : Grain;
