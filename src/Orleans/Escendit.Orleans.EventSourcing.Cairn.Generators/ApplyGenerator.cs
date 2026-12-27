// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Generators;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

/// <summary>
/// Writes the <c>Apply</c> of every <c>partial</c> journal aggregate that doesn't write its own: a dispatch of each
/// event to the most specific <c>Apply</c> method of the aggregate's state.
/// </summary>
/// <remarks>
/// <para>
/// The events are the concrete types that derive from the aggregate's event base type in that type's assembly: the
/// ones the silo's startup checks require to be registered. A state's <c>Apply</c> takes an event, or its
/// <c>IJournalEnvelope&lt;TEvent&gt;</c>, of the event's own type or of a type the event derives from.
/// </para>
/// <para>
/// An event goes to the <c>Apply</c> for its own type, else for its nearest base class, else for its most specific
/// interface; for one type, the envelope's before the event's. A missing, ambiguous, or malformed <c>Apply</c> fails
/// the build.
/// </para>
/// </remarks>
[Generator(LanguageNames.CSharp)]
public sealed class ApplyGenerator : IIncrementalGenerator
{
    /// <summary>
    /// The name of the pipeline step that builds the grains' models, for tests of its caching.
    /// </summary>
    public const string ModelStep = "CairnGrainModels";

    /// <summary>
    /// The generator's name, in the generated code's <c>GeneratedCode</c> attribute.
    /// </summary>
    internal const string Tool = "Escendit.Orleans.EventSourcing.Cairn.Generators";

    /// <summary>
    /// Gets the generator's version, in the generated code's <c>GeneratedCode</c> attribute.
    /// </summary>
    /// <value>The version of the generator's assembly.</value>
    internal static string Version { get; } = typeof(ApplyGenerator).Assembly.GetName().Version?.ToString() ?? "0.0.0.0";

    /// <inheritdoc />
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var models = context.SyntaxProvider
            .CreateSyntaxProvider(
                static (node, _) => node is ClassDeclarationSyntax { BaseList: not null },
                static (syntax, cancellationToken) => Transform(syntax, cancellationToken))
            .Where(static model => model is not null)
            .WithTrackingName(ModelStep);

        context.RegisterSourceOutput(models, static (output, model) =>
        {
            foreach (var diagnostic in model!.Diagnostics)
            {
                output.ReportDiagnostic(diagnostic.ToDiagnostic());
            }

            if (model.CanGenerate)
            {
                output.AddSource(model.HintName, ApplyEmitter.Emit(model));
            }
        });
    }

    // One model per grain: a partial grain is looked at from its first declaration only.
    private static GrainModel? Transform(GeneratorSyntaxContext syntax, CancellationToken cancellationToken)
    {
        if (syntax.SemanticModel.GetDeclaredSymbol(syntax.Node, cancellationToken) is not INamedTypeSymbol grain
            || grain.DeclaringSyntaxReferences.FirstOrDefault() is not { } first
            || first.SyntaxTree != syntax.Node.SyntaxTree
            || first.Span != syntax.Node.Span)
        {
            return null;
        }

        return GrainModelBuilder.Build(grain, syntax.SemanticModel.Compilation, cancellationToken);
    }
}
