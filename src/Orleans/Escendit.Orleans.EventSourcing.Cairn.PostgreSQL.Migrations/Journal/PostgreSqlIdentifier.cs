// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Migrations.Journal;

using System.Text;
using System.Text.RegularExpressions;

/// <summary>
/// Checks and quotes PostgreSQL identifiers.
/// </summary>
internal static partial class PostgreSqlIdentifier
{
    /// <summary>
    /// PostgreSQL's identifier limit (<c>NAMEDATALEN - 1</c>). A longer identifier is silently truncated.
    /// </summary>
    public const int MaxBytes = 63;

    /// <summary>
    /// Returns whether an identifier matches <c>^[a-z][a-z0-9_]*$</c> and fits <see cref="MaxBytes"/>.
    /// </summary>
    /// <param name="identifier">The identifier, or <see langword="null"/>, which isn't simple.</param>
    /// <returns><see langword="true"/> if it's simple.</returns>
    public static bool IsSimple(string? identifier) =>
        identifier is not null && identifier.Length <= MaxBytes && SimpleIdentifier().IsMatch(identifier);

    /// <summary>
    /// Quotes an identifier that isn't derived from an aggregate type, such as a role name: wraps it in double quotes
    /// and doubles every double quote inside it.
    /// </summary>
    /// <param name="identifier">The identifier.</param>
    /// <param name="paramName">The name of the parameter that holds it, for the exception.</param>
    /// <returns>The quoted identifier.</returns>
    /// <exception cref="ArgumentException">
    /// The identifier is empty or white space, holds a NUL, or is longer than <see cref="MaxBytes"/> bytes in UTF-8.
    /// </exception>
    public static string Quote(string identifier, string paramName)
    {
        if (identifier is null)
        {
            throw new ArgumentNullException(paramName);
        }

        if (string.IsNullOrWhiteSpace(identifier)
            || identifier.Contains('\0', StringComparison.Ordinal)
            || Encoding.UTF8.GetByteCount(identifier) > MaxBytes)
        {
            throw new ArgumentException(
                $"An identifier must not be empty or hold a NUL, and must be at most {MaxBytes} bytes long in UTF-8.",
                paramName);
        }

        return "\"" + identifier.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
    }

    // \z, not $: $ also matches before a trailing newline.
    [GeneratedRegex(@"^[a-z][a-z0-9_]*\z", RegexOptions.CultureInvariant)]
    private static partial Regex SimpleIdentifier();
}
