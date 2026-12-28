// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Relay.Nats;

using System.Diagnostics;
using System.Globalization;
using CloudNative.CloudEvents;

/// <summary>
/// Checks a relayed event against the documented rules of the NATS stream provider, so that an event the provider can
/// never accept is caught with a named reason before any event of its batch is published (ADR 0012).
/// </summary>
/// <remarks>
/// <para>
/// The provider's own envelope validator and subject rules aren't public, so this mirrors what its documentation says,
/// and never more: a check stricter than the provider would stop a partition the provider would publish. The tests
/// hold it to the provider's public mapper where they overlap.
/// </para>
/// <list type="bullet">
/// <item>The <c>type</c> is the prefix, then <c>{domain}.{entity}.{event}.v{major}</c>: four subject tokens, none
/// with a <c>/</c>, and a major that's an ASCII number without leading zeros.</item>
/// <item>The organization is one subject token without a <c>/</c>; the aggregate id, the <c>subject</c>, is one
/// subject token, which may hold a <c>/</c>.</item>
/// <item><c>source</c>, and a <c>dataref</c> that's set, are URI references; <c>datacontenttype</c> is an RFC 2046
/// media type, as the CloudEvents SDK requires; and <c>dataschema</c> is an absolute URI: the provider requires it,
/// where Cairn doesn't.</item>
/// <item>An optional attribute that's set isn't blank, and a <c>traceparent</c> is a W3C <c>traceparent</c> as the
/// provider reads it: exactly <c>00-{trace-id}-{parent-id}-{flags}</c>, in lower-case hex, with ids that aren't all
/// zeros.</item>
/// <item>No string attribute holds a control character (U+0000 to U+001F, U+007F to U+009F): the CloudEvents SDK
/// can't hold one.</item>
/// </list>
/// <para>
/// A reason never holds the attribute's value: it may be an organization or an aggregate id.
/// </para>
/// </remarks>
internal static class RelayedEventNatsCheck
{
    /// <summary>
    /// The number of tokens of an event type: <c>{domain}.{entity}.{event}.v{major}</c>.
    /// </summary>
    private const int EventTypeTokens = 4;

    /// <summary>
    /// The length of a W3C <c>traceparent</c> of version <c>00</c>, with its 2-digit flags.
    /// </summary>
    private const int TraceParentLength = 55;

    /// <summary>
    /// The only <c>traceparent</c> version the provider accepts, with its delimiter.
    /// </summary>
    private const string TraceParentVersion = "00-";

    /// <summary>
    /// The positions of the delimiters of a W3C <c>traceparent</c>: after the 2-digit version, the 32-digit trace id,
    /// and the 16-digit parent id.
    /// </summary>
    private static readonly int[] TraceParentDelimiters = [2, 35, 52];

    /// <summary>
    /// Finds why an event can never be published.
    /// </summary>
    /// <param name="relayedEvent">The event.</param>
    /// <param name="typePrefix">The provider's type prefix, such as <c>com.example.</c>.</param>
    /// <returns>The exception that says why, or <see langword="null"/> when the provider can publish the event.</returns>
    public static RelayedEventNotPublishableException? Find(RelayedEvent relayedEvent, string typePrefix)
    {
        ArgumentNullException.ThrowIfNull(relayedEvent);
        ArgumentNullException.ThrowIfNull(typePrefix);

        var problem = FindType(relayedEvent.Type, typePrefix)
            ?? FindToken("organization", relayedEvent.Organization, allowSlash: false)
            ?? FindToken("subject", relayedEvent.Subject, allowSlash: true)
            ?? FindUriReference("source", relayedEvent.Source)
            ?? FindDataContentType(relayedEvent.DataContentType)
            ?? FindDataSchema(relayedEvent.DataSchema)
            ?? FindOptional("partitionkey", relayedEvent.PartitionKey)
            ?? (relayedEvent.DataRef is { } dataRef ? FindUriReference("dataref", dataRef) : null)
            ?? FindTraceParent(relayedEvent.TraceParent)
            ?? FindOptional("tracestate", relayedEvent.TraceState)
            ?? FindRequired("authtype", relayedEvent.AuthType)
            ?? FindRequired("authid", relayedEvent.AuthId);
        return problem is ({ } attribute, { } reason)
            ? new RelayedEventNotPublishableException(relayedEvent.Id, attribute, reason)
            : null;
    }

    /// <summary>
    /// Throws if an event can never be published.
    /// </summary>
    /// <param name="relayedEvent">The event.</param>
    /// <param name="typePrefix">The provider's type prefix.</param>
    /// <exception cref="RelayedEventNotPublishableException">The provider can never publish the event.</exception>
    public static void ThrowIfNotPublishable(RelayedEvent relayedEvent, string typePrefix)
    {
        if (Find(relayedEvent, typePrefix) is { } exception)
        {
            throw exception;
        }
    }

    private static (string Attribute, string Reason)? FindType(string type, string typePrefix)
    {
        if (!type.StartsWith(typePrefix, StringComparison.Ordinal))
        {
            return ("type", $"doesn't start with the stream provider's type prefix '{typePrefix}'");
        }

        var tokens = type[typePrefix.Length..].Split('.');
        if (tokens.Length != EventTypeTokens)
        {
            return ("type", "isn't the type prefix followed by {domain}.{entity}.{event}.v{major}");
        }

        foreach (var token in tokens)
        {
            if (FindTokenReason(token, allowSlash: false) is { } reason)
            {
                return ("type", $"has a token that {reason}");
            }
        }

        return IsMajor(tokens[^1])
            ? null
            : ("type", "doesn't end in v{major}, a number without leading zeros");
    }

    private static (string Attribute, string Reason)? FindToken(string attribute, string value, bool allowSlash) =>
        FindTokenReason(value, allowSlash) is { } reason ? (attribute, $"isn't one NATS subject token: it {reason}") : null;

    // The rules of the provider's SubjectToken: not empty, and no '.', white space, '*', '>', or invisible format
    // character (such as U+200B, U+FEFF, or a bidirectional override).
    private static string? FindTokenReason(string token, bool allowSlash)
    {
        if (token.Length == 0)
        {
            return "is empty";
        }

        foreach (var character in token)
        {
            if (char.IsControl(character))
            {
                return "contains a control character";
            }

            switch (character)
            {
                case '.':
                    return "contains a '.'";
                case '*':
                    return "contains a '*'";
                case '>':
                    return "contains a '>'";
                case '/' when !allowSlash:
                    return "contains a '/'";
                default:
                    if (char.IsWhiteSpace(character))
                    {
                        return "contains white space";
                    }

                    if (char.GetUnicodeCategory(character) == UnicodeCategory.Format)
                    {
                        return "contains an invisible format character";
                    }

                    break;
            }
        }

        return null;
    }

    // v, then an ASCII number without leading zeros, such as v0, v1, or v12.
    private static bool IsMajor(string token)
    {
        if (token.Length < 2 || token[0] != 'v')
        {
            return false;
        }

        var digits = token.AsSpan(1);
        return !digits.ContainsAnyExceptInRange('0', '9') && (digits.Length == 1 || digits[0] != '0');
    }

    private static (string Attribute, string Reason)? FindRequired(string attribute, string value) =>
        string.IsNullOrWhiteSpace(value) ? (attribute, "is blank") : FindControl(attribute, value);

    private static (string Attribute, string Reason)? FindOptional(string attribute, string? value) =>
        value switch
        {
            null => null,
            _ when string.IsNullOrWhiteSpace(value) => (attribute, "is set, but blank"),
            _ => FindControl(attribute, value),
        };

    private static (string Attribute, string Reason)? FindControl(string attribute, string value) =>
        value.AsSpan().ContainsAnyInRange('\u0000', '\u001F') || value.AsSpan().ContainsAnyInRange('\u007F', '\u009F')
            ? (attribute, "contains a control character")
            : null;

    private static (string Attribute, string Reason)? FindUriReference(string attribute, string value) =>
        FindRequired(attribute, value)
            ?? (Uri.TryCreate(value, UriKind.RelativeOrAbsolute, out _) ? null : (attribute, "isn't a URI reference"));

    // The CloudEvents SDK's own rule, so the check can never disagree with it: its setter throws on a value that isn't
    // an RFC 2046 media type.
    private static (string Attribute, string Reason)? FindDataContentType(string dataContentType)
    {
        if (FindRequired("datacontenttype", dataContentType) is { } problem)
        {
            return problem;
        }

        try
        {
            _ = new CloudEvent { DataContentType = dataContentType };
            return null;
        }
        catch (ArgumentException)
        {
            return ("datacontenttype", "isn't an RFC 2046 media type");
        }
    }

    private static (string Attribute, string Reason)? FindDataSchema(string? dataSchema)
    {
        if (dataSchema is null)
        {
            return ("dataschema", "is missing, and the stream provider requires it");
        }

        return Uri.TryCreate(dataSchema, UriKind.Absolute, out _) ? null : ("dataschema", "isn't an absolute URI");
    }

    private static (string Attribute, string Reason)? FindTraceParent(string? traceParent)
    {
        if (traceParent is null)
        {
            return null;
        }

        // The provider's rule: the delimiters, then ActivityContext.TryParse, which takes lower-case hex only and
        // rejects ids that are all zeros, but doesn't check the delimiters itself.
        var wellFormed = traceParent.Length == TraceParentLength
            && traceParent.StartsWith(TraceParentVersion, StringComparison.Ordinal)
            && Array.TrueForAll(TraceParentDelimiters, index => traceParent[index] == '-')
            && ActivityContext.TryParse(traceParent, traceState: null, out _);
        return wellFormed
            ? null
            : ("traceparent", "isn't a W3C traceparent: 00-{trace-id}-{parent-id}-{flags}, in lower-case hex");
    }
}
