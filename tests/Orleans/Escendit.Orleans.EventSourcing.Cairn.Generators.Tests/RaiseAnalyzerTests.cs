// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Generators.Tests;

using System.Globalization;
using Microsoft.CodeAnalysis;
using Xunit;

/// <summary>
/// Tests that a journal aggregate raises its events only with <c>Execute</c>.
/// </summary>
public class RaiseAnalyzerTests
{
    private const string Events = """
        namespace Sales;

        public abstract record OrderEvent : IJournalEvent;

        public sealed record OrderPlaced(decimal Amount) : OrderEvent;

        public sealed class OrderState;
        """;

    /// <summary>
    /// Each of Orleans' own ways to raise or confirm, called in a journal aggregate, fails the build, naming it.
    /// </summary>
    /// <param name="call">The call.</param>
    /// <param name="method">The method it calls.</param>
    /// <returns>A task that completes when the test has run.</returns>
    [Theory]
    [InlineData("RaiseEvent(envelope);", "RaiseEvent")]
    [InlineData("RaiseEvents([envelope]);", "RaiseEvents")]
    [InlineData("_ = RaiseConditionalEvent(envelope);", "RaiseConditionalEvent")]
    [InlineData("_ = RaiseConditionalEvents([envelope]);", "RaiseConditionalEvents")]
    [InlineData("_ = ConfirmEvents();", "ConfirmEvents")]
    public async Task GivenAGrainThatRaisesPastExecuteWhenAnalyzingThenReportsIt(string call, string method)
    {
        var grain = $$"""
        namespace Sales;

        public sealed class OrderGrain : JournaledAggregate<OrderState, OrderEvent>
        {
            public void Raise(IJournalEnvelope<OrderEvent> envelope)
            {
                {{call}}
            }

            protected override void Apply(OrderState state, IJournalEnvelope<OrderEvent> envelope) { }
        }
        """;
        var diagnostics = await Compile.AnalyzeAsync(Events, grain);

        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal(("CAIRN007", DiagnosticSeverity.Error), (diagnostic.Id, diagnostic.Severity));
        Assert.Contains($"OrderGrain calls {method}", diagnostic.GetMessage(CultureInfo.InvariantCulture), StringComparison.Ordinal);
    }

    /// <summary>
    /// A journal aggregate that raises with <c>Execute</c> is fine.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenAGrainThatRaisesWithExecuteWhenAnalyzingThenReportsNothing()
    {
        var grain = """
        namespace Sales;

        public sealed class OrderGrain : JournaledAggregate<OrderState, OrderEvent>
        {
            public System.Threading.Tasks.Task Place() => Execute(_ => [new OrderPlaced(1m)]);

            protected override void Apply(OrderState state, IJournalEnvelope<OrderEvent> envelope) { }
        }
        """;
        var diagnostics = await Compile.AnalyzeAsync(Events, grain);

        Assert.Empty(diagnostics);
    }

    /// <summary>
    /// A plain Orleans journaled grain, which isn't a journal aggregate, raises as Orleans lets it.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenAPlainJournaledGrainThatRaisesWhenAnalyzingThenReportsNothing()
    {
        var grain = """
        namespace Sales;

        public sealed class PlainGrain : global::Orleans.EventSourcing.JournaledGrain<OrderState, OrderEvent>
        {
            public void Place() => RaiseEvent(new OrderPlaced(1m));
        }
        """;
        var diagnostics = await Compile.AnalyzeAsync(Events, grain);

        Assert.Empty(diagnostics);
    }
}
