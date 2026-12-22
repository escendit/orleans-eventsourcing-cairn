// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Testing.Sales;

/// <summary>
/// One script of commands on a new <c>sales.order</c>, the same under every log-consistency provider: both of the
/// order's rules, accepted commands, and two deactivations, each followed by a replay. Each step records its outcome
/// and the snapshot after it.
/// </summary>
public static class SalesOrderScenario
{
    /// <summary>
    /// The actor type the script's commands run as.
    /// </summary>
    public const string ActorType = "app_user";

    /// <summary>
    /// The actor id the script's commands run as.
    /// </summary>
    public const string ActorId = "user-01";

    /// <summary>
    /// Runs the script on a new order, as <see cref="ActorType"/> <see cref="ActorId"/>.
    /// </summary>
    /// <param name="order">The order, which has no events yet.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The steps, in order.</returns>
    public static async Task<IReadOnlyList<SalesOrderStep>> RunAsync(
        ISalesOrderGrain order,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(order);
        JournalRequestContext.SetActor(ActorType, ActorId);

        List<SalesOrderStep> steps = [];
        async Task Step(string call, Func<Task> run)
        {
            string? rejection = null;
            try
            {
                await run();
            }
            catch (InvalidOperationException exception)
            {
                rejection = exception.Message;
            }

            steps.Add(new SalesOrderStep(
                call,
                rejection is null ? SalesOrderStepOutcome.Accepted : SalesOrderStepOutcome.Rejected,
                rejection,
                await order.GetSnapshot(cancellationToken)));
        }

        await Step("GetSnapshot()", () => Task.CompletedTask);
        await Step("AddLine(sku-1, 1)", () => order.AddLine("sku-1", 1, cancellationToken));
        await Step("Place(80.00, CHF)", () => order.Place(80.00m, "CHF", cancellationToken));
        await Step("Place(90.00, EUR)", () => order.Place(90.00m, "EUR", cancellationToken));
        await Step("AddLine(sku-1, 2)", () => order.AddLine("sku-1", 2, cancellationToken));
        await Step("AddLine(sku-2, 3)", () => order.AddLine("sku-2", 3, cancellationToken));
        await Step("Deactivate()", () => order.Deactivate(cancellationToken));
        await Step("AddLine(sku-3, 1)", () => order.AddLine("sku-3", 1, cancellationToken));
        await Step("Deactivate()", () => order.Deactivate(cancellationToken));
        return steps;
    }
}
