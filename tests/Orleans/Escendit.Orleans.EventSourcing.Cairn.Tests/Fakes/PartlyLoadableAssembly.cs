// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Tests.Fakes;

using System.Reflection;

/// <summary>
/// An assembly whose types partly fail to load, as when one of them needs a dependency that isn't deployed:
/// <see cref="GetTypes"/> throws a <see cref="ReflectionTypeLoadException"/> that holds the types that did load, and
/// <see langword="null"/> for each that didn't.
/// </summary>
/// <param name="loaded">The types that load.</param>
public sealed class PartlyLoadableAssembly(params Type[] loaded) : Assembly
{
    /// <inheritdoc />
    public override Type[] GetTypes() =>
        throw new ReflectionTypeLoadException(
            [.. loaded, null],
            [new TypeLoadException("A type of the assembly needs a dependency that isn't deployed.")]);
}
