// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Generators.Tests;

using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Xunit;

/// <summary>
/// The outcome of running the generator on a compilation.
/// </summary>
/// <param name="Diagnostics">The generator's diagnostics.</param>
/// <param name="Sources">The generated sources, by hint name.</param>
/// <param name="CompilationErrors">The errors of the compilation with the generated sources in it.</param>
internal sealed record GeneratorRun(
    ImmutableArray<Diagnostic> Diagnostics,
    ImmutableDictionary<string, string> Sources,
    ImmutableArray<Diagnostic> CompilationErrors)
{
    /// <summary>
    /// Gets the one generated source.
    /// </summary>
    /// <value>The source.</value>
    public string Source => Assert.Single(Sources).Value;

    /// <summary>
    /// Gets the ids of the generator's diagnostics, in order.
    /// </summary>
    /// <value>The ids.</value>
    public IEnumerable<string> Ids => Diagnostics.Select(diagnostic => diagnostic.Id).Order(StringComparer.Ordinal);
}
