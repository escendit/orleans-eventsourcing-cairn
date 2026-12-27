// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Generators;

/// <summary>
/// A type that contains a grain, for the partial declaration around the generated member.
/// </summary>
/// <param name="Keyword">The type's keyword, such as <c>class</c> or <c>record struct</c>.</param>
/// <param name="Name">The type's name, with its type parameters.</param>
internal sealed record ContainingTypeModel(string Keyword, string Name);
