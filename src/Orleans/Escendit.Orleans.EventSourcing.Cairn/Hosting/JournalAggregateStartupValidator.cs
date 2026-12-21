// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Hosting;

using Escendit.Orleans.EventSourcing.Cairn.Events;
using global::Orleans;
using global::Orleans.Runtime;
using Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Runs the journal aggregate checks when the silo starts, at <see cref="ServiceLifecycleStage.RuntimeInitialize"/>,
/// so a misconfigured silo never becomes active.
/// </summary>
/// <param name="services">The silo's services, from which the checked catalog is built.</param>
internal sealed class JournalAggregateStartupValidator(IServiceProvider services) : ILifecycleParticipant<ISiloLifecycle>
{
    /// <inheritdoc />
    public void Participate(ISiloLifecycle lifecycle)
    {
        ArgumentNullException.ThrowIfNull(lifecycle);
        lifecycle.Subscribe(nameof(JournalAggregateStartupValidator), ServiceLifecycleStage.RuntimeInitialize, Validate);
    }

    // Building the catalog runs the checks, and throws with every problem, which stops the silo.
    private Task Validate(CancellationToken cancellationToken)
    {
        _ = services.GetRequiredService<JournalAggregateCatalog>();
        return Task.CompletedTask;
    }
}
