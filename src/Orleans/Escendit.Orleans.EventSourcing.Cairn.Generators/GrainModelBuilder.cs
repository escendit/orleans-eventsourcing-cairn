// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Generators;

using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

/// <summary>
/// Finds, for one grain, the state's <c>Apply</c> for each of its events, and the problems that keep its dispatch from
/// being written.
/// </summary>
internal static class GrainModelBuilder
{
    /// <summary>
    /// The metadata name of the journal aggregate base class.
    /// </summary>
    public const string JournaledAggregateName = "Escendit.Orleans.EventSourcing.Cairn.JournaledAggregate`2";

    /// <summary>
    /// The metadata name of the envelope interface.
    /// </summary>
    public const string EnvelopeName = "Escendit.Orleans.EventSourcing.Cairn.IJournalEnvelope`1";

    /// <summary>
    /// The metadata name of the journal event marker interface.
    /// </summary>
    public const string JournalEventName = "Escendit.Orleans.EventSourcing.Cairn.IJournalEvent";

    private const string ApplyName = "Apply";

    private static readonly SymbolDisplayFormat FullyQualified = SymbolDisplayFormat.FullyQualifiedFormat
        .WithMiscellaneousOptions(SymbolDisplayMiscellaneousOptions.UseSpecialTypes
            | SymbolDisplayMiscellaneousOptions.EscapeKeywordIdentifiers);

    /// <summary>
    /// Finds the journal aggregate base class of a type.
    /// </summary>
    /// <param name="type">The type.</param>
    /// <param name="journaledAggregate">The journal aggregate base class's definition.</param>
    /// <returns>The constructed base class, or <see langword="null"/> when the type doesn't derive from it.</returns>
    public static INamedTypeSymbol? FindJournaledAggregate(INamedTypeSymbol type, INamedTypeSymbol journaledAggregate)
    {
        for (var current = type.BaseType; current is not null; current = current.BaseType)
        {
            if (SymbolEqualityComparer.Default.Equals(current.OriginalDefinition, journaledAggregate))
            {
                return current;
            }
        }

        return null;
    }

    /// <summary>
    /// Builds the model of a grain.
    /// </summary>
    /// <param name="grain">The grain.</param>
    /// <param name="compilation">The compilation.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>
    /// The model, or <see langword="null"/> when the type isn't a concrete journal aggregate, or overrides
    /// <c>Apply</c> itself.
    /// </returns>
    public static GrainModel? Build(INamedTypeSymbol grain, Compilation compilation, CancellationToken cancellationToken)
    {
        var journaledAggregate = compilation.GetTypeByMetadataName(JournaledAggregateName);
        var envelope = compilation.GetTypeByMetadataName(EnvelopeName);
        var journalEvent = compilation.GetTypeByMetadataName(JournalEventName);
        if (journaledAggregate is null || envelope is null || journalEvent is null
            || grain.TypeKind != TypeKind.Class || grain.IsAbstract || grain.IsStatic
            || FindJournaledAggregate(grain, journaledAggregate) is not { } aggregate
            || OverridesApply(grain, aggregate))
        {
            return null;
        }

        var state = aggregate.TypeArguments[0];
        var eventBase = aggregate.TypeArguments[1];
        var context = new Context(grain, compilation, envelope, journalEvent);
        var diagnostics = ImmutableArray.CreateBuilder<DiagnosticModel>();
        var cases = ImmutableArray<EventCaseModel>.Empty;
        if (FindUnsupported(grain, state, eventBase, journalEvent) is { } reason)
        {
            diagnostics.Add(DiagnosticModel.Of(CairnDiagnostics.Unsupported, grain, Name(grain), reason));
        }
        else if (FindNotPartial(grain) is { } notPartial)
        {
            diagnostics.Add(DiagnosticModel.Of(CairnDiagnostics.NotPartial, grain, Name(grain), Name(notPartial)));
        }
        else
        {
            cases = Dispatch(context, (INamedTypeSymbol)state, (INamedTypeSymbol)eventBase, diagnostics, cancellationToken);
        }

        return new GrainModel(
            HintName(grain),
            Namespace(grain),
            new EquatableArray<ContainingTypeModel>(ContainingTypes(grain)),
            Identifier(grain.Name),
            state.ToDisplayString(FullyQualified),
            eventBase.ToDisplayString(FullyQualified),
            new EquatableArray<EventCaseModel>(cases),
            new EquatableArray<DiagnosticModel>(diagnostics.ToImmutable()));
    }

    // A grain, or a class between it and JournaledAggregate, that overrides Apply dispatches on its own.
    private static bool OverridesApply(INamedTypeSymbol grain, INamedTypeSymbol aggregate)
    {
        for (var type = grain;
             type is not null && !SymbolEqualityComparer.Default.Equals(type, aggregate);
             type = type.BaseType)
        {
            if (type.GetMembers(ApplyName).OfType<IMethodSymbol>().Any(method => method is { IsOverride: true, Parameters.Length: 2 }))
            {
                return true;
            }
        }

        return false;
    }

    private static string? FindUnsupported(
        INamedTypeSymbol grain,
        ITypeSymbol state,
        ITypeSymbol eventBase,
        INamedTypeSymbol journalEvent)
    {
        if (grain.IsGenericType || ContainingTypesOf(grain).Any(type => type.IsGenericType))
        {
            return "it's generic";
        }

        if (state is not INamedTypeSymbol || eventBase is not INamedTypeSymbol)
        {
            return "its state or its event type is a type parameter";
        }

        return SymbolEqualityComparer.Default.Equals(eventBase, journalEvent)
            ? "its event type is IJournalEvent itself, not an event base type of its own"
            : null;
    }

    // The grain and every type that contains it are declared partial in every one of their declarations.
    private static INamedTypeSymbol? FindNotPartial(INamedTypeSymbol grain) =>
        new[] { grain }.Concat(ContainingTypesOf(grain)).FirstOrDefault(type => !type.DeclaringSyntaxReferences
            .Select(reference => reference.GetSyntax())
            .All(syntax => syntax is TypeDeclarationSyntax declaration
                && declaration.Modifiers.Any(modifier => modifier.IsKind(SyntaxKind.PartialKeyword))));

    private static ImmutableArray<EventCaseModel> Dispatch(
        Context context,
        INamedTypeSymbol state,
        INamedTypeSymbol eventBase,
        ImmutableArray<DiagnosticModel>.Builder diagnostics,
        CancellationToken cancellationToken)
    {
        var candidates = FindCandidates(context, state, diagnostics);
        var events = FindEvents(eventBase, cancellationToken);
        var used = new HashSet<IMethodSymbol>(SymbolEqualityComparer.Default);
        var cases = ImmutableArray.CreateBuilder<EventCaseModel>();
        foreach (var @event in events)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!context.Compilation.IsSymbolAccessibleWithin(@event, context.Grain))
            {
                diagnostics.Add(DiagnosticModel.Of(
                    CairnDiagnostics.Unsupported,
                    context.Grain,
                    Name(context.Grain),
                    $"its event {Name(@event)} isn't accessible from it"));
                continue;
            }

            var best = Choose(@event, candidates, out var tied);
            if (best is { } chosen)
            {
                used.Add(chosen.Method);
                cases.Add(new EventCaseModel(
                    @event.ToDisplayString(FullyQualified),
                    chosen.Target.ToDisplayString(FullyQualified),
                    chosen.Envelope));
            }
            else if (tied.Length > 1)
            {
                // Reported once, as ambiguous: the tied methods aren't also unused.
                used.UnionWith(tied.Select(candidate => candidate.Method));
                diagnostics.Add(DiagnosticModel.Of(
                    CairnDiagnostics.AmbiguousApply,
                    context.Grain,
                    Name(state),
                    Name(@event),
                    string.Join(" and ", tied.Select(candidate => Describe(candidate.Method))),
                    @event.Name));
            }
            else
            {
                diagnostics.Add(DiagnosticModel.Of(
                    CairnDiagnostics.MissingApply,
                    context.Grain,
                    Name(state),
                    Name(@event),
                    Name(context.Grain),
                    @event.Name));
            }
        }

        foreach (var unused in candidates.Select(candidate => candidate.Method).Where(method => !used.Contains(method)))
        {
            diagnostics.Add(DiagnosticModel.Of(
                CairnDiagnostics.UnusedApply,
                unused,
                Name(state),
                Describe(unused),
                Name(context.Grain)));
        }

        return cases.ToImmutable();
    }

    // The public instance methods named Apply of the state and its base classes; one that can't fold an event is a
    // problem, so a mistyped Apply never goes unnoticed. A base class's Apply that a more derived class overrides or
    // hides, with the same parameters, isn't one of them: a call on the state never reaches it.
    private static List<Candidate> FindCandidates(
        Context context,
        INamedTypeSymbol state,
        ImmutableArray<DiagnosticModel>.Builder diagnostics)
    {
        var candidates = new List<Candidate>();
        var found = new List<IMethodSymbol>();
        for (var type = state; type is not null && type.SpecialType != SpecialType.System_Object; type = type.BaseType)
        {
            foreach (var method in type.GetMembers(ApplyName).OfType<IMethodSymbol>())
            {
                if (method is not { MethodKind: MethodKind.Ordinary, DeclaredAccessibility: Accessibility.Public, IsStatic: false }
                    || found.Any(derived => HasSameParameters(derived, method)))
                {
                    continue;
                }

                found.Add(method);

                if (FindShapeProblem(context, method, out var target, out var envelope) is { } problem)
                {
                    diagnostics.Add(DiagnosticModel.Of(
                        CairnDiagnostics.MalformedApply,
                        method,
                        Name(state),
                        Describe(method),
                        problem));
                }
                else
                {
                    candidates.Add(new Candidate(method, target!, envelope));
                }
            }
        }

        return candidates;
    }

    private static string? FindShapeProblem(
        Context context,
        IMethodSymbol method,
        out INamedTypeSymbol? target,
        out bool envelope)
    {
        target = null;
        envelope = false;
        if (!method.ReturnsVoid)
        {
            return $"returns {method.ReturnType.ToDisplayString()}";
        }

        if (method.IsGenericMethod)
        {
            return "is generic";
        }

        if (method.Parameters.Length != 1)
        {
            return $"takes {method.Parameters.Length} parameters";
        }

        var parameter = method.Parameters[0];
        if (parameter.RefKind != RefKind.None)
        {
            return "takes its parameter by reference";
        }

        if (parameter.Type is INamedTypeSymbol { IsGenericType: true } generic
            && SymbolEqualityComparer.Default.Equals(generic.OriginalDefinition, context.Envelope)
            && generic.TypeArguments[0] is INamedTypeSymbol enveloped)
        {
            target = enveloped;
            envelope = true;
            return null;
        }

        if (parameter.Type is INamedTypeSymbol { IsReferenceType: true } plain && IsAssignable(plain, context.JournalEvent))
        {
            target = plain;
            return null;
        }

        return $"takes {parameter.Type.ToDisplayString()}, which is neither an event nor an event's envelope";
    }

    // The events check 2 of the startup checks finds: every concrete, non-generic class in the event base type's
    // assembly that derives from it. The most derived come first, so no case of the dispatch hides a later one.
    private static List<INamedTypeSymbol> FindEvents(INamedTypeSymbol eventBase, CancellationToken cancellationToken)
    {
        var events = new List<INamedTypeSymbol>();
        var types = new Stack<INamespaceOrTypeSymbol>();
        types.Push(eventBase.ContainingAssembly.GlobalNamespace);
        while (types.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var current = types.Pop();
            foreach (var member in current.GetMembers())
            {
                if (member is INamespaceSymbol ns)
                {
                    types.Push(ns);
                }
                else if (member is INamedTypeSymbol type)
                {
                    types.Push(type);
                    if (type is { TypeKind: TypeKind.Class, IsAbstract: false, IsStatic: false }
                        && !type.IsGenericType
                        && !ContainingTypesOf(type).Any(containing => containing.IsGenericType)
                        && IsAssignable(type, eventBase))
                    {
                        events.Add(type);
                    }
                }
            }
        }

        return
        [
            .. events
                .OrderByDescending(Depth)
                .ThenBy(type => type.ToDisplayString(), StringComparer.Ordinal),
        ];
    }

    // The state's best Apply for an event: for its own type, else for its nearest base class, else for its most
    // specific interface; for one type, the envelope's before the event's.
    private static Candidate? Choose(INamedTypeSymbol @event, List<Candidate> candidates, out ImmutableArray<Candidate> tied)
    {
        tied = ImmutableArray<Candidate>.Empty;
        var fits = candidates.Where(candidate => IsAssignable(@event, candidate.Target)).ToList();
        if (fits.Count == 0)
        {
            return null;
        }

        var classes = fits.Where(candidate => candidate.Target.TypeKind != TypeKind.Interface).ToList();
        IEnumerable<Candidate> best;
        if (classes.Count > 0)
        {
            var nearest = classes.Min(candidate => Distance(@event, candidate.Target));
            best = classes.Where(candidate => Distance(@event, candidate.Target) == nearest);
        }
        else
        {
            best = fits.Where(candidate => !fits.Any(other =>
                !SymbolEqualityComparer.Default.Equals(other.Target, candidate.Target)
                && IsAssignable(other.Target, candidate.Target)));
        }

        var targets = best.GroupBy(candidate => candidate.Target, SymbolEqualityComparer.Default).ToList();
        if (targets.Count > 1)
        {
            tied = [.. targets.SelectMany(target => target)];
            return null;
        }

        return targets[0].OrderByDescending(candidate => candidate.Envelope).First();
    }

    // The parameters of a constructed base class's method are its type arguments, so an override of a generic base
    // class's Apply has the same parameters as the method it overrides.
    private static bool HasSameParameters(IMethodSymbol derived, IMethodSymbol method) =>
        derived.Parameters.Length == method.Parameters.Length
        && derived.Parameters.Zip(method.Parameters, (first, second) =>
                first.RefKind == second.RefKind && SymbolEqualityComparer.Default.Equals(first.Type, second.Type))
            .All(same => same);

    private static bool IsAssignable(INamedTypeSymbol type, INamedTypeSymbol target)
    {
        for (var current = type; current is not null; current = current.BaseType)
        {
            if (SymbolEqualityComparer.Default.Equals(current, target))
            {
                return true;
            }
        }

        return type.AllInterfaces.Contains(target, SymbolEqualityComparer.Default);
    }

    private static int Distance(INamedTypeSymbol type, INamedTypeSymbol target)
    {
        var distance = 0;
        for (var current = type; current is not null; current = current.BaseType, distance++)
        {
            if (SymbolEqualityComparer.Default.Equals(current, target))
            {
                return distance;
            }
        }

        return int.MaxValue;
    }

    private static int Depth(INamedTypeSymbol type)
    {
        var depth = 0;
        for (var current = type.BaseType; current is not null; current = current.BaseType)
        {
            depth++;
        }

        return depth;
    }

    private static IEnumerable<INamedTypeSymbol> ContainingTypesOf(INamedTypeSymbol type)
    {
        for (var containing = type.ContainingType; containing is not null; containing = containing.ContainingType)
        {
            yield return containing;
        }
    }

    private static ImmutableArray<ContainingTypeModel> ContainingTypes(INamedTypeSymbol grain) =>
        [
            .. ContainingTypesOf(grain)
                .Reverse()
                .Select(type => new ContainingTypeModel(Keyword(type), Identifier(type.Name))),
        ];

    // The grain's namespace as the generated code writes it, or null for the global one.
    private static string? Namespace(INamedTypeSymbol grain) =>
        grain.ContainingNamespace.IsGlobalNamespace
            ? null
            : string.Join(".", NamespacesOf(grain).Select(ns => Identifier(ns.Name)));

    // The grain's namespace and the ones around it, outermost first.
    private static Stack<INamespaceSymbol> NamespacesOf(INamedTypeSymbol grain)
    {
        var namespaces = new Stack<INamespaceSymbol>();
        for (var ns = grain.ContainingNamespace; ns is { IsGlobalNamespace: false }; ns = ns.ContainingNamespace)
        {
            namespaces.Push(ns);
        }

        return namespaces;
    }

    // A name as the generated code writes it: a keyword, such as event, is written @event.
    private static string Identifier(string name) =>
        SyntaxFacts.GetKeywordKind(name) == SyntaxKind.None ? name : "@" + name;

    private static string Keyword(INamedTypeSymbol type) =>
        (type.IsRecord, type.TypeKind) switch
        {
            (true, TypeKind.Struct) => "record struct",
            (true, _) => "record",
            (_, TypeKind.Struct) => "struct",
            (_, TypeKind.Interface) => "interface",
            _ => "class",
        };

    // Unique per grain: neither '.' nor '+' can be part of a name, so the namespaces, joined with '.', and the types
    // the grain is nested in, joined with '+', name one grain only.
    private static string HintName(INamedTypeSymbol grain) =>
        string.Join(".", NamespacesOf(grain).Select(ns => ns.Name))
        + (grain.ContainingNamespace.IsGlobalNamespace ? string.Empty : ".")
        + string.Join("+", ContainingTypesOf(grain).Reverse().Append(grain).Select(type => type.Name))
        + ".Apply.g.cs";

    private static string Name(ISymbol symbol) => symbol.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat);

    private static string Describe(IMethodSymbol method) =>
        $"{method.Name}({string.Join(", ", method.Parameters.Select(parameter => parameter.Type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)))})";

    // One of the state's Apply methods, and what it takes.
    private sealed record Candidate(IMethodSymbol Method, INamedTypeSymbol Target, bool Envelope);

    // What every step of the model needs.
    private sealed record Context(
        INamedTypeSymbol Grain,
        Compilation Compilation,
        INamedTypeSymbol Envelope,
        INamedTypeSymbol JournalEvent);
}
