// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Relay.Diagnostics;

using System.Diagnostics;

/// <summary>
/// One attempt to publish a batch, in progress: its span, if anyone listens, and when it started.
/// </summary>
/// <param name="Activity">The span, or <see langword="null"/>.</param>
/// <param name="StartedAt">The timestamp it started at, from the relay's <see cref="TimeProvider"/>.</param>
/// <param name="Relay">The relay's name.</param>
/// <param name="AggregateType">The aggregate type.</param>
internal readonly record struct PublishOperation(Activity? Activity, long StartedAt, string Relay, string AggregateType);
