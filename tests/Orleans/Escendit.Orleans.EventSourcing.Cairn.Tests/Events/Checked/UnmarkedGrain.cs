// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Tests.Events.Checked;

using Escendit.Orleans.EventSourcing.Cairn.Testing.Sales;
using global::Orleans.EventSourcing;

/// <summary>
/// A journaled grain without <see cref="AggregateAttribute"/>.
/// </summary>
public sealed class UnmarkedGrain : JournaledGrain<SalesOrderState, SalesOrderEvent>;
