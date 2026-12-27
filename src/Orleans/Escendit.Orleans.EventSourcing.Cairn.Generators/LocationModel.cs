// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Generators;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

/// <summary>
/// Where a diagnostic is reported, without the syntax tree, so a model holding it compares by value.
/// </summary>
/// <param name="FilePath">The file's path.</param>
/// <param name="Span">The span in the file.</param>
/// <param name="LineSpan">The lines and columns of the span.</param>
internal sealed record LocationModel(string FilePath, TextSpan Span, LinePositionSpan LineSpan)
{
    /// <summary>
    /// Takes the source location of a symbol, or of its first declaration.
    /// </summary>
    /// <param name="symbol">The symbol.</param>
    /// <returns>The location, or <see langword="null"/> when the symbol isn't in source.</returns>
    public static LocationModel? Of(ISymbol symbol)
    {
        var location = symbol.Locations.FirstOrDefault(candidate => candidate.IsInSource);
        return location is null
            ? null
            : new LocationModel(location.SourceTree!.FilePath, location.SourceSpan, location.GetLineSpan().Span);
    }

    /// <summary>
    /// Creates the location again.
    /// </summary>
    /// <returns>The location.</returns>
    public Location ToLocation() => Location.Create(FilePath, Span, LineSpan);
}
