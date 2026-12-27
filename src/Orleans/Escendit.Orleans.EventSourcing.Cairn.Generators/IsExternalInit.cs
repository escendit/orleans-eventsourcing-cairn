// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace System.Runtime.CompilerServices;

using System.Diagnostics.CodeAnalysis;

/// <summary>
/// Lets the compiler emit init accessors, which records need, on netstandard2.0, which has no such type.
/// </summary>
[SuppressMessage(
    "Minor Code Smell",
    "S2094:Classes should not be empty",
    Justification = "False positive: the compiler needs only a type of this name to emit init accessors; netstandard2.0 has none, and the polyfill is empty by design.")]
internal static class IsExternalInit;
