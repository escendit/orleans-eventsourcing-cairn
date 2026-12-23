// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Tests.Snapshots.Contracts;

using System.Text.Json.Serialization;

/// <summary>
/// The source-generated metadata of the state contracts the hash is tested on.
/// </summary>
[JsonSerializable(typeof(PlainState))]
[JsonSerializable(typeof(CSharpRenamedState))]
[JsonSerializable(typeof(JsonRenamedState))]
[JsonSerializable(typeof(AddedState))]
[JsonSerializable(typeof(RetypedState))]
[JsonSerializable(typeof(NodeState))]
[JsonSerializable(typeof(IShape))]
[JsonSerializable(typeof(IShapeWithSquare))]
[JsonSerializable(typeof(IShapeRenamed))]
[JsonSerializable(typeof(PriorityState))]
[JsonSerializable(typeof(RenumberedPriorityState))]
internal sealed partial class ContractJson : JsonSerializerContext;
