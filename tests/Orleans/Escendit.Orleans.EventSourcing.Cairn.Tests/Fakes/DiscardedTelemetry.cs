// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Tests.Fakes;

using System.Diagnostics.Metrics;
using Escendit.Orleans.EventSourcing.Cairn.Diagnostics;
using Escendit.Orleans.EventSourcing.Cairn.Testing.Fakes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>
/// Journal telemetry for tests that don't check it: its metrics go to a meter factory of its own, which nothing
/// listens to, and its logs nowhere.
/// </summary>
internal static class DiscardedTelemetry
{
    private static readonly ServiceProvider Services = new ServiceCollection().AddMetrics().BuildServiceProvider();

    /// <summary>
    /// Gets the telemetry.
    /// </summary>
    /// <value>The telemetry.</value>
    public static JournalTelemetry Instance { get; } = new(
        Services.GetRequiredService<IMeterFactory>(),
        new FixedTimeProvider(DateTimeOffset.UnixEpoch),
        NullLogger<JournalTelemetry>.Instance);
}
