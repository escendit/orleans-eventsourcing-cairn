// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Events;

using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;

/// <summary>
/// A CloudEvent <c>type</c> split into its name and its major version: <c>com.example.sales.order.placed.v2</c> is
/// the name <c>com.example.sales.order.placed</c> at major 2.
/// </summary>
/// <param name="Name">The name, without the version.</param>
/// <param name="Major">The major version, from 1.</param>
internal readonly record struct EventTypeName(string Name, int Major)
{
    private static readonly SearchValues<char> Digits = SearchValues.Create("0123456789");

    /// <summary>
    /// Gets the same name at the previous major, or <see langword="null"/> at major 1.
    /// </summary>
    /// <value>The previous major's type.</value>
    public EventTypeName? Previous => Major > 1 ? this with { Major = Major - 1 } : null;

    /// <summary>
    /// Parses a <c>type</c> that ends in <c>.v&lt;major&gt;</c>, with a major from 1 and no leading zero.
    /// </summary>
    /// <param name="type">The type.</param>
    /// <param name="name">The parsed type, when it's valid.</param>
    /// <returns><see langword="true"/> if <paramref name="type"/> is valid.</returns>
    public static bool TryParse(string? type, [NotNullWhen(true)] out EventTypeName? name)
    {
        name = null;
        var separator = type?.LastIndexOf(".v", StringComparison.Ordinal) ?? -1;
        if (type is null || separator <= 0 || type[separator - 1] == '.')
        {
            return false;
        }

        var major = type.AsSpan(separator + 2);
        if (major.IsEmpty
            || major[0] == '0'
            || major.ContainsAnyExcept(Digits)
            || !int.TryParse(major, NumberStyles.None, CultureInfo.InvariantCulture, out var value))
        {
            return false;
        }

        name = new EventTypeName(type[..separator], value);
        return true;
    }

    /// <summary>
    /// Formats the type as stored: <c>&lt;name&gt;.v&lt;major&gt;</c>.
    /// </summary>
    /// <returns>The type.</returns>
    public override string ToString() => $"{Name}.v{Major.ToString(CultureInfo.InvariantCulture)}";
}
