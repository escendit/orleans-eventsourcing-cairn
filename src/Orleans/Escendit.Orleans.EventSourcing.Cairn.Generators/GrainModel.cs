// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Generators;

/// <summary>
/// What the generator found about one grain: the dispatch to write, and the problems to report.
/// </summary>
/// <param name="HintName">The generated file's name.</param>
/// <param name="Namespace">The grain's namespace, or <see langword="null"/> for the global one.</param>
/// <param name="ContainingTypes">The types that contain the grain, outermost first.</param>
/// <param name="GrainName">The grain's name.</param>
/// <param name="StateType">The grain's state type, fully qualified.</param>
/// <param name="EventBaseType">The grain's event base type, fully qualified.</param>
/// <param name="Cases">The dispatch's cases, most specific event first.</param>
/// <param name="Diagnostics">The problems found.</param>
internal sealed record GrainModel(
    string HintName,
    string? Namespace,
    EquatableArray<ContainingTypeModel> ContainingTypes,
    string GrainName,
    string StateType,
    string EventBaseType,
    EquatableArray<EventCaseModel> Cases,
    EquatableArray<DiagnosticModel> Diagnostics)
{
    /// <summary>
    /// Gets a value indicating whether the dispatch can be written: no problem found is an error.
    /// </summary>
    /// <value><see langword="true"/> when there's no error.</value>
    public bool CanGenerate => Diagnostics.All(diagnostic => !CairnDiagnostics.IsError(diagnostic.Id));
}
