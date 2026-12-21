// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Upcasting;

/// <summary>
/// One upcaster: from an older major's CLR type to the next major's.
/// </summary>
/// <remarks>
/// The stored <c>type</c> of <paramref name="From"/> isn't configured: it's the type of <paramref name="To"/>, one
/// major lower, so every upcaster is one step.
/// </remarks>
/// <param name="From">The older major's CLR type, as stored.</param>
/// <param name="To">The next major's CLR type.</param>
/// <param name="Deserialize">Reads UTF-8 JSON as an event of <paramref name="From"/>, with its source-generated metadata.</param>
/// <param name="Upcast">Turns an event of <paramref name="From"/> into one of <paramref name="To"/>. Pure.</param>
internal sealed record UpcasterRegistration(
    Type From,
    Type To,
    Func<ReadOnlyMemory<byte>, object?> Deserialize,
    Func<object, object?> Upcast);
