// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Generators;

using Microsoft.CodeAnalysis;

/// <summary>
/// The diagnostics of the Cairn generator and analyzer.
/// </summary>
internal static class CairnDiagnostics
{
    /// <summary>
    /// The category of every Cairn diagnostic.
    /// </summary>
    public const string Category = "Cairn";

    /// <summary>
    /// An event of the grain has no <c>Apply</c> on its state.
    /// </summary>
    public static readonly DiagnosticDescriptor MissingApply = new(
        "CAIRN001",
        "An event has no Apply on the state",
        "{0} has no Apply for {1}, an event of {2}. Add Apply(IJournalEnvelope<{3}>) or Apply({3}) to {0}, or one for a type the event derives from.",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        description: "Every concrete type that derives from a journal aggregate's event base type, in that type's assembly, is folded by one public Apply method of the aggregate's state.");

    /// <summary>
    /// Two <c>Apply</c> methods of the state are equally good for an event.
    /// </summary>
    public static readonly DiagnosticDescriptor AmbiguousApply = new(
        "CAIRN002",
        "Two Apply methods on the state fit an event equally well",
        "{0} has more than one Apply that fits {1} equally well: {2}. Keep one, or add Apply({3}).",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        description: "An event goes to the Apply for its own type, else for its nearest base class, else for its most specific interface. Two interfaces neither of which derives from the other tie.");

    /// <summary>
    /// A public <c>Apply</c> method of the state doesn't take an event or its envelope.
    /// </summary>
    public static readonly DiagnosticDescriptor MalformedApply = new(
        "CAIRN003",
        "An Apply method on the state has the wrong shape",
        "{0}.{1} {2}: a state's public Apply returns void and takes one event, or one IJournalEnvelope<TEvent>",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        description: "Every public instance method named Apply on a journal aggregate's state is one the generated dispatch may call, so a mistyped one fails the build instead of being left out.");

    /// <summary>
    /// The grain isn't <c>partial</c>, and doesn't override <c>Apply</c>.
    /// </summary>
    public static readonly DiagnosticDescriptor NotPartial = new(
        "CAIRN004",
        "The grain isn't partial",
        "{0} isn't partial, and doesn't override Apply: declare {1} partial so Cairn writes its Apply, or override Apply yourself",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        description: "Cairn writes a journal aggregate's Apply into a partial declaration of the grain, and of every type that contains it.");

    /// <summary>
    /// The generator can't write the grain's <c>Apply</c>.
    /// </summary>
    public static readonly DiagnosticDescriptor Unsupported = new(
        "CAIRN005",
        "Cairn can't write the grain's Apply",
        "Cairn can't write the Apply of {0}: {1}. Override Apply yourself.",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        description: "A generic grain, a grain whose event type is IJournalEvent itself, and a grain one of whose events it can't name write their own Apply.");

    /// <summary>
    /// An <c>Apply</c> method of the state fits no event.
    /// </summary>
    public static readonly DiagnosticDescriptor UnusedApply = new(
        "CAIRN006",
        "An Apply method on the state fits no event",
        "{0}.{1} fits no event of {2}, or every event it fits has a more specific Apply",
        Category,
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "An Apply that the generated dispatch never calls is dead code, such as one left behind for a removed event.");

    /// <summary>
    /// A grain raises events past <c>Execute</c>.
    /// </summary>
    public static readonly DiagnosticDescriptor RaisePastExecute = new(
        "CAIRN007",
        "A journal aggregate raises events past Execute",
        "{0} calls {1}: a journal aggregate raises events with Execute, which creates their metadata, checks them, and decides again after a conflict",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        description: "Orleans' RaiseEvent, RaiseEvents, RaiseConditionalEvent, RaiseConditionalEvents, and ConfirmEvents bypass the metadata, the checks, and the conflict handling of a journal aggregate's Execute.");

    private static readonly DiagnosticDescriptor[] All =
        [MissingApply, AmbiguousApply, MalformedApply, NotPartial, Unsupported, UnusedApply, RaisePastExecute];

    /// <summary>
    /// Finds a descriptor by its id.
    /// </summary>
    /// <param name="id">The id.</param>
    /// <returns>The descriptor.</returns>
    public static DiagnosticDescriptor Find(string id) => All.First(descriptor => descriptor.Id == id);

    /// <summary>
    /// Tells whether a descriptor's diagnostics are errors.
    /// </summary>
    /// <param name="id">The descriptor's id.</param>
    /// <returns><see langword="true"/> for an error.</returns>
    public static bool IsError(string id) => Find(id).DefaultSeverity == DiagnosticSeverity.Error;
}
