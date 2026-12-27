// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Tests.Events.Checked;

using Escendit.Orleans.EventSourcing.Cairn.Testing.Sales;

/// <summary>
/// An event of the <c>sales.order</c> aggregate declared outside its event base type's assembly, so the
/// <c>Apply</c> the Cairn source generator writes for a <c>sales.order</c> grain has no case for it.
/// </summary>
/// <param name="Note">The note.</param>
public sealed record ForeignOrderNoted(string Note) : SalesOrderEvent;
