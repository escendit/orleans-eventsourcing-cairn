// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Generators;

using System.Collections.Immutable;
using Microsoft.CodeAnalysis;

/// <summary>
/// A diagnostic the generator reports, comparable by value.
/// </summary>
/// <param name="Id">The descriptor's id, such as <c>CAIRN001</c>.</param>
/// <param name="Location">Where it's reported, or <see langword="null"/> for none.</param>
/// <param name="Arguments">The message's arguments.</param>
internal sealed record DiagnosticModel(string Id, LocationModel? Location, EquatableArray<string> Arguments)
{
    /// <summary>
    /// Creates a diagnostic model.
    /// </summary>
    /// <param name="descriptor">The descriptor.</param>
    /// <param name="symbol">The symbol it's reported on.</param>
    /// <param name="arguments">The message's arguments.</param>
    /// <returns>The model.</returns>
    public static DiagnosticModel Of(DiagnosticDescriptor descriptor, ISymbol symbol, params string[] arguments) =>
        new(descriptor.Id, LocationModel.Of(symbol), new EquatableArray<string>(arguments.ToImmutableArray()));

    /// <summary>
    /// Creates the diagnostic.
    /// </summary>
    /// <returns>The diagnostic.</returns>
    public Diagnostic ToDiagnostic() =>
        Diagnostic.Create(
            CairnDiagnostics.Find(Id),
            Location?.ToLocation() ?? Microsoft.CodeAnalysis.Location.None,
            Arguments.ToArray<object>());
}
