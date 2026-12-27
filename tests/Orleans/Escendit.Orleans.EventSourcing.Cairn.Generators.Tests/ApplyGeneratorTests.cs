// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Generators.Tests;

using System.Globalization;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

/// <summary>
/// Tests the <c>Apply</c> the generator writes for a partial journal aggregate, and the problems it reports instead.
/// </summary>
public class ApplyGeneratorTests
{
    private const string Events = """
        namespace Sales;

        public abstract record OrderEvent : IJournalEvent;

        public sealed record OrderPlaced(decimal Amount) : OrderEvent;

        public sealed record OrderNoted(string Note) : OrderEvent;
        """;

    private const string State = """
        namespace Sales;

        public sealed class OrderState
        {
            public void Apply(OrderEvent any) { }
        }
        """;

    private const string Grain = """
        namespace Sales;

        public sealed partial class OrderGrain : JournaledAggregate<OrderState, OrderEvent>;
        """;

    /// <summary>
    /// Each event goes to the state's <c>Apply</c> for its type: in its envelope, or on its own. The result compiles.
    /// </summary>
    [Fact]
    public void GivenAnApplyForEachEventWhenGeneratingThenEachEventGoesToItsApply()
    {
        var state = """
        namespace Sales;

        public sealed class OrderState
        {
            public void Apply(IJournalEnvelope<OrderPlaced> placed) { }

            public void Apply(OrderNoted noted) { }
        }
        """;
        var run = Compile.Generate(Events, Grain, state);

        Assert.Empty(run.Diagnostics);
        Assert.Empty(run.CompilationErrors);
        AssertFollows(
            run.Source,
            "case global::Sales.OrderPlaced:",
            "state.Apply(global::Escendit.Orleans.EventSourcing.Cairn.JournalEnvelope.Narrow<global::Sales.OrderPlaced, global::Sales.OrderEvent>(envelope));");
        AssertFollows(run.Source, "case global::Sales.OrderNoted @event:", "state.Apply((global::Sales.OrderNoted)@event);");
        Assert.Contains("protected override void Apply(global::Sales.OrderState state", run.Source, StringComparison.Ordinal);
    }

    /// <summary>
    /// An <c>Apply</c> for a middle class of the hierarchy takes every event below it that has none of its own, and
    /// the events further down come first, so no case hides a later one.
    /// </summary>
    [Fact]
    public void GivenAnApplyForAMiddleClassWhenGeneratingThenTheEventsBelowItGoToIt()
    {
        var events = """
        namespace Sales;

        public abstract record OrderEvent : IJournalEvent;

        public sealed record OrderPlaced(decimal Amount) : OrderEvent;

        public abstract record LineEvent(string Sku) : OrderEvent;

        public sealed record LineAdded(string Sku, int Quantity) : LineEvent(Sku);

        public sealed record LineRemoved(string Sku) : LineEvent(Sku);
        """;
        var state = """
        namespace Sales;

        public sealed class OrderState
        {
            public void Apply(OrderPlaced placed) { }

            public void Apply(IJournalEnvelope<LineEvent> line) { }
        }
        """;
        var run = Compile.Generate(events, Grain, state);

        Assert.Empty(run.Diagnostics);
        Assert.Empty(run.CompilationErrors);
        Assert.Contains("JournalEnvelope.Narrow<global::Sales.LineEvent, global::Sales.OrderEvent>", run.Source, StringComparison.Ordinal);
        var added = run.Source.IndexOf("case global::Sales.LineAdded:", StringComparison.Ordinal);
        var removed = run.Source.IndexOf("case global::Sales.LineRemoved:", StringComparison.Ordinal);
        var placed = run.Source.IndexOf("case global::Sales.OrderPlaced @event:", StringComparison.Ordinal);
        Assert.True(added >= 0 && removed >= 0 && placed > added && placed > removed, run.Source);
    }

    /// <summary>
    /// An <c>Apply</c> for an interface the events implement takes them, when no class of theirs has one.
    /// </summary>
    [Fact]
    public void GivenAnApplyForAnInterfaceWhenGeneratingThenTheEventsThatImplementItGoToIt()
    {
        var events = """
        namespace Sales;

        public interface ILineEvent : IJournalEvent;

        public abstract record OrderEvent : IJournalEvent;

        public sealed record LineAdded(string Sku) : OrderEvent, ILineEvent;

        public sealed record LineRemoved(string Sku) : OrderEvent, ILineEvent;
        """;
        var state = """
        namespace Sales;

        public sealed class OrderState
        {
            public void Apply(IJournalEnvelope<ILineEvent> line) { }
        }
        """;
        var run = Compile.Generate(events, Grain, state);

        Assert.Empty(run.Diagnostics);
        Assert.Empty(run.CompilationErrors);
        Assert.Equal(2, CountOf(run.Source, "JournalEnvelope.Narrow<global::Sales.ILineEvent, global::Sales.OrderEvent>"));
    }

    /// <summary>
    /// For one type, the <c>Apply</c> that takes the envelope wins over the one that takes the event.
    /// </summary>
    [Fact]
    public void GivenBothFormsForOneTypeWhenGeneratingThenTheEnvelopeWins()
    {
        var state = """
        namespace Sales;

        public sealed class OrderState
        {
            public void Apply(IJournalEnvelope<OrderEvent> any) { }

            public void Apply(OrderEvent any) { }
        }
        """;
        var run = Compile.Generate(Events, Grain, state);

        Assert.Empty(run.CompilationErrors);
        Assert.Equal(2, CountOf(run.Source, "JournalEnvelope.Narrow<global::Sales.OrderEvent, global::Sales.OrderEvent>"));
        Assert.Equal("CAIRN006", Assert.Single(run.Diagnostics).Id);
    }

    /// <summary>
    /// The <c>Apply</c> for an event's own type wins over the one for its base type, whatever the form.
    /// </summary>
    [Fact]
    public void GivenAnApplyForTheEventAndOneForItsBaseWhenGeneratingThenTheEventsOwnWins()
    {
        var state = """
        namespace Sales;

        public sealed class OrderState
        {
            public void Apply(OrderPlaced placed) { }

            public void Apply(IJournalEnvelope<OrderEvent> any) { }
        }
        """;
        var run = Compile.Generate(Events, Grain, state);

        Assert.Empty(run.Diagnostics);
        Assert.Empty(run.CompilationErrors);
        Assert.Contains("case global::Sales.OrderPlaced @event:", run.Source, StringComparison.Ordinal);
        Assert.Contains("Narrow<global::Sales.OrderEvent, global::Sales.OrderEvent>", run.Source, StringComparison.Ordinal);
    }

    /// <summary>
    /// The events of an event base type in another assembly are that assembly's.
    /// </summary>
    [Fact]
    public void GivenEventsInAReferencedAssemblyWhenGeneratingThenEachGoesToItsApply()
    {
        var events = Compile.ToReference(Compile.Library("Events", [Events]));
        var state = """
        namespace Sales;

        public sealed class OrderState
        {
            public void Apply(OrderPlaced placed) { }

            public void Apply(OrderNoted noted) { }
        }
        """;
        var compilation = Compile.Library("Grains", [Grain, state], events);

        var run = Compile.Generate(compilation);

        Assert.Empty(run.Diagnostics);
        Assert.Empty(run.CompilationErrors);
        Assert.Contains("case global::Sales.OrderNoted @event:", run.Source, StringComparison.Ordinal);
    }

    /// <summary>
    /// A grain nested in partial types gets its <c>Apply</c> inside them.
    /// </summary>
    [Fact]
    public void GivenAGrainNestedInPartialTypesWhenGeneratingThenItCompiles()
    {
        var grain = """
        namespace Sales;

        public static partial class Grains
        {
            public partial record class Holder
            {
                public sealed partial class OrderGrain : JournaledAggregate<OrderState, OrderEvent>;
            }
        }
        """;
        var run = Compile.Generate(Events, State, grain);

        Assert.Empty(run.Diagnostics);
        Assert.Empty(run.CompilationErrors);
        Assert.Contains("partial record Holder", run.Source, StringComparison.Ordinal);
    }

    /// <summary>
    /// Grains whose full names differ only where one has a <c>_</c> and another a <c>.</c> each get an <c>Apply</c> of
    /// their own, in a source of their own.
    /// </summary>
    [Fact]
    public void GivenGrainsWhoseNamesDifferOnlyInPunctuationWhenGeneratingThenEachGetsItsApply()
    {
        var grains = """
        namespace Sales
        {
            public sealed partial class Order_Grain : JournaledAggregate<OrderState, OrderEvent>;
        }

        namespace Sales.Order_
        {
            public sealed partial class Grain : JournaledAggregate<Sales.OrderState, Sales.OrderEvent>;
        }

        namespace Sales.Order
        {
            public sealed partial class Grain : JournaledAggregate<Sales.OrderState, Sales.OrderEvent>;
        }
        """;
        var run = Compile.Generate(Events, State, grains);

        Assert.Empty(run.Diagnostics);
        Assert.Empty(run.CompilationErrors);
        Assert.Equal(3, run.Sources.Count);
    }

    /// <summary>
    /// A grain, a type it's nested in, or its namespace, named with a C# keyword gets an <c>Apply</c> that compiles.
    /// </summary>
    [Fact]
    public void GivenNamesThatAreKeywordsWhenGeneratingThenItCompiles()
    {
        var grain = """
        namespace Sales.@event;

        public static partial class @class
        {
            public sealed partial class @base : JournaledAggregate<Sales.OrderState, Sales.OrderEvent>;
        }
        """;
        var run = Compile.Generate(Events, State, grain);

        Assert.Empty(run.Diagnostics);
        Assert.Empty(run.CompilationErrors);
        Assert.Contains("partial class @base", run.Source, StringComparison.Ordinal);
    }

    /// <summary>
    /// An <c>Apply</c> that the state overrides, or hides with <see langword="new"/>, is one method: only the state's
    /// own is used, and the base class's isn't reported as fitting no event.
    /// </summary>
    /// <param name="baseState">The state's base class.</param>
    /// <param name="extends">The base class, as the state derives from it.</param>
    /// <param name="apply">The state's own <c>Apply</c>.</param>
    [Theory]
    [InlineData("public abstract class StateBase { public virtual void Apply(OrderEvent any) { } }", "StateBase", "public override void Apply(OrderEvent any) { }")]
    [InlineData("public abstract class StateBase<T> { public virtual void Apply(OrderEvent any) { } }", "StateBase<int>", "public override void Apply(OrderEvent any) { }")]
    [InlineData("public abstract class StateBase<T> where T : OrderEvent { public virtual void Apply(T any) { } }", "StateBase<OrderEvent>", "public override void Apply(OrderEvent any) { }")]
    [InlineData("public abstract class StateBase { public void Apply(OrderEvent any) { } }", "StateBase", "public new void Apply(OrderEvent any) { }")]
    [InlineData("public abstract class StateBase<T> { public void Apply(IJournalEnvelope<OrderEvent> any) { } }", "StateBase<int>", "public new void Apply(IJournalEnvelope<OrderEvent> any) { }")]
    public void GivenAnApplyTheStateOverridesOrHidesWhenGeneratingThenReportsNothing(string baseState, string extends, string apply)
    {
        var state = $$"""
        namespace Sales;

        {{baseState}}

        public sealed class OrderState : {{extends}}
        {
            {{apply}}
        }
        """;
        var run = Compile.Generate(Events, Grain, state);

        Assert.Empty(run.Diagnostics);
        Assert.Empty(run.CompilationErrors);
    }

    /// <summary>
    /// A grain that overrides <c>Apply</c> itself is left alone: nothing is generated or reported.
    /// </summary>
    [Fact]
    public void GivenAGrainThatOverridesApplyWhenGeneratingThenNothingIsGenerated()
    {
        var grain = """
        namespace Sales;

        public sealed class OrderState;

        public sealed class OrderGrain : JournaledAggregate<OrderState, OrderEvent>
        {
            protected override void Apply(OrderState state, IJournalEnvelope<OrderEvent> envelope) { }
        }
        """;
        var run = Compile.Generate(Events, grain);

        Assert.Empty(run.Diagnostics);
        Assert.Empty(run.Sources);
        Assert.Empty(run.CompilationErrors);
    }

    /// <summary>
    /// An event with no <c>Apply</c> on the state fails the build, naming the state and the event.
    /// </summary>
    [Fact]
    public void GivenAnEventWithNoApplyWhenGeneratingThenReportsIt()
    {
        var state = """
        namespace Sales;

        public sealed class OrderState
        {
            public void Apply(OrderPlaced placed) { }
        }
        """;
        var run = Compile.Generate(Events, Grain, state);

        var diagnostic = Assert.Single(run.Diagnostics);
        Assert.Equal(("CAIRN001", DiagnosticSeverity.Error), (diagnostic.Id, diagnostic.Severity));
        Assert.Contains("OrderState has no Apply for OrderNoted", diagnostic.GetMessage(CultureInfo.InvariantCulture), StringComparison.Ordinal);

        // On the grain's declaration: after the two usings, the namespace, and a blank line.
        Assert.Equal(("Grains1.cs", 4), (diagnostic.Location.GetLineSpan().Path, diagnostic.Location.GetLineSpan().StartLinePosition.Line));
        Assert.Empty(run.Sources);
    }

    /// <summary>
    /// Two <c>Apply</c> methods for unrelated interfaces of one event fail the build: neither is more specific.
    /// </summary>
    [Fact]
    public void GivenTwoInterfaceAppliesThatTieWhenGeneratingThenReportsThem()
    {
        var events = """
        namespace Sales;

        public interface IAudited : IJournalEvent;

        public interface IPriced : IJournalEvent;

        public abstract record OrderEvent : IJournalEvent;

        public sealed record OrderPlaced(decimal Amount) : OrderEvent, IAudited, IPriced;
        """;
        var state = """
        namespace Sales;

        public sealed class OrderState
        {
            public void Apply(IAudited audited) { }

            public void Apply(IPriced priced) { }
        }
        """;
        var run = Compile.Generate(events, Grain, state);

        var diagnostic = Assert.Single(run.Diagnostics);
        Assert.Equal("CAIRN002", diagnostic.Id);
        Assert.Contains("Apply(IAudited) and Apply(IPriced)", diagnostic.GetMessage(CultureInfo.InvariantCulture), StringComparison.Ordinal);
    }

    /// <summary>
    /// A public <c>Apply</c> that doesn't return <see langword="void"/>, takes another number of parameters, or takes
    /// something that isn't an event fails the build.
    /// </summary>
    /// <param name="apply">The malformed method.</param>
    /// <param name="problem">The problem it's reported with.</param>
    [Theory]
    [InlineData("public int Apply(OrderPlaced placed) => 0;", "returns int")]
    [InlineData("public void Apply(OrderPlaced placed, int count) { }", "takes 2 parameters")]
    [InlineData("public void Apply(string text) { }", "takes string, which is neither an event")]
    [InlineData("public void Apply<T>(T @event) { }", "is generic")]
    [InlineData("public void Apply(ref OrderPlaced placed) { }", "by reference")]
    public void GivenAMalformedApplyWhenGeneratingThenReportsIt(string apply, string problem)
    {
        var state = $$"""
        namespace Sales;

        public sealed class OrderState
        {
            public void Apply(OrderEvent any) { }

            {{apply}}
        }
        """;
        var run = Compile.Generate(Events, Grain, state);

        var diagnostic = Assert.Single(run.Diagnostics);
        Assert.Equal("CAIRN003", diagnostic.Id);
        Assert.Contains(problem, diagnostic.GetMessage(CultureInfo.InvariantCulture), StringComparison.Ordinal);
    }

    /// <summary>
    /// A grain that isn't partial, or is nested in a type that isn't, and doesn't override <c>Apply</c>, fails the
    /// build.
    /// </summary>
    /// <param name="grain">The grain's declaration.</param>
    [Theory]
    [InlineData("public sealed class OrderGrain : JournaledAggregate<OrderState, OrderEvent>;")]
    [InlineData("public static class Grains { public sealed partial class OrderGrain : JournaledAggregate<OrderState, OrderEvent>; }")]
    public void GivenAGrainThatIsNotPartialWhenGeneratingThenReportsIt(string grain)
    {
        var run = Compile.Generate(Events, State, "namespace Sales;" + Environment.NewLine + grain);

        Assert.Equal("CAIRN004", Assert.Single(run.Diagnostics).Id);
        Assert.Empty(run.Sources);
    }

    /// <summary>
    /// A generic grain, and a grain whose event type is <c>IJournalEvent</c> itself, can't have their
    /// <c>Apply</c> written.
    /// </summary>
    /// <param name="grain">The grain's declaration.</param>
    /// <param name="reason">Why it's reported.</param>
    [Theory]
    [InlineData("public sealed partial class OrderGrain<T> : JournaledAggregate<OrderState, OrderEvent>;", "it's generic")]
    [InlineData("public sealed partial class OrderGrain : JournaledAggregate<OrderState, IJournalEvent>;", "IJournalEvent itself")]
    public void GivenAGrainCairnCannotHandleWhenGeneratingThenReportsIt(string grain, string reason)
    {
        var run = Compile.Generate(Events, State, "namespace Sales;" + Environment.NewLine + grain);

        var diagnostic = Assert.Single(run.Diagnostics);
        Assert.Equal("CAIRN005", diagnostic.Id);
        Assert.Contains(reason, diagnostic.GetMessage(CultureInfo.InvariantCulture), StringComparison.Ordinal);
    }

    /// <summary>
    /// An <c>Apply</c> that fits no event is reported as a warning, on the method, and the dispatch is still written.
    /// </summary>
    [Fact]
    public void GivenAnApplyThatFitsNoEventWhenGeneratingThenWarnsAndStillGenerates()
    {
        var state = """
        namespace Sales;

        public sealed record ArchiveEvent : IJournalEvent;

        public sealed class OrderState
        {
            public void Apply(OrderEvent any) { }

            public void Apply(ArchiveEvent archived) { }
        }
        """;
        var run = Compile.Generate(Events, Grain, state);

        var diagnostic = Assert.Single(run.Diagnostics);
        Assert.Equal(("CAIRN006", DiagnosticSeverity.Warning), (diagnostic.Id, diagnostic.Severity));
        Assert.Contains("Apply(ArchiveEvent)", diagnostic.GetMessage(CultureInfo.InvariantCulture), StringComparison.Ordinal);
        Assert.Single(run.Sources);
        Assert.Empty(run.CompilationErrors);
    }

    /// <summary>
    /// A change that touches no grain leaves the grains' models as they were, so their sources aren't written again.
    /// </summary>
    [Fact]
    public void GivenAnUnrelatedChangeWhenGeneratingAgainThenTheModelsAreUnchanged()
    {
        var compilation = Compile.Library("Grains", [Events, Grain, State]);
        var driver = Compile.Driver().RunGenerators(compilation, TestContext.Current.CancellationToken);

        driver = driver.RunGenerators(
            compilation.AddSyntaxTrees(CSharpSyntaxTree.ParseText(
                "namespace Other; public static class Unrelated;",
                cancellationToken: TestContext.Current.CancellationToken)),
            TestContext.Current.CancellationToken);

        var steps = driver.GetRunResult().Results.Single().TrackedSteps[ApplyGenerator.ModelStep];
        Assert.All(
            steps.SelectMany(step => step.Outputs),
            output => Assert.True(
                output.Reason is IncrementalStepRunReason.Cached or IncrementalStepRunReason.Unchanged,
                output.Reason.ToString()));
    }

    // The generated source holds the two lines, one after the other, whatever their indentation.
    private static void AssertFollows(string source, string first, string second)
    {
        var lines = source.Split('\n').Select(line => line.Trim()).ToList();
        var index = lines.IndexOf(first);
        Assert.True(index >= 0 && index + 1 < lines.Count && lines[index + 1] == second, source);
    }

    private static int CountOf(string text, string value)
    {
        var count = 0;
        for (var index = text.IndexOf(value, StringComparison.Ordinal);
             index >= 0;
             index = text.IndexOf(value, index + value.Length, StringComparison.Ordinal))
        {
            count++;
        }

        return count;
    }
}
