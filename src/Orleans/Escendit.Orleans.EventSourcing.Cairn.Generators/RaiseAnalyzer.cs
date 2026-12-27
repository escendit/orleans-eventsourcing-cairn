// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Generators;

using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

/// <summary>
/// Reports a journal aggregate that raises events with Orleans' own methods, past <c>Execute</c>, which creates their
/// metadata, checks them, and decides again after a conflict.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class RaiseAnalyzer : DiagnosticAnalyzer
{
    private const string JournaledGrainName = "Orleans.EventSourcing.JournaledGrain`2";

    private static readonly ImmutableHashSet<string> RaiseMethods = ImmutableHashSet.Create(
        StringComparer.Ordinal,
        "RaiseEvent",
        "RaiseEvents",
        "RaiseConditionalEvent",
        "RaiseConditionalEvents",
        "ConfirmEvents");

    /// <inheritdoc />
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        ImmutableArray.Create(CairnDiagnostics.RaisePastExecute);

    /// <inheritdoc />
    public override void Initialize(AnalysisContext context)
    {
        if (context is null)
        {
            throw new ArgumentNullException(nameof(context));
        }

        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(static start =>
        {
            var journaledGrain = start.Compilation.GetTypeByMetadataName(JournaledGrainName);
            var journaledAggregate = start.Compilation.GetTypeByMetadataName(GrainModelBuilder.JournaledAggregateName);
            if (journaledGrain is null || journaledAggregate is null)
            {
                return;
            }

            start.RegisterOperationAction(
                operation => Analyze(operation, journaledGrain, journaledAggregate),
                OperationKind.Invocation,
                OperationKind.MethodReference);
        });
    }

    private static void Analyze(
        OperationAnalysisContext context,
        INamedTypeSymbol journaledGrain,
        INamedTypeSymbol journaledAggregate)
    {
        var method = context.Operation switch
        {
            IInvocationOperation invocation => invocation.TargetMethod,
            IMethodReferenceOperation reference => reference.Method,
            _ => null,
        };
        if (method is null
            || !RaiseMethods.Contains(method.Name)
            || !SymbolEqualityComparer.Default.Equals(method.OriginalDefinition.ContainingType?.OriginalDefinition, journaledGrain))
        {
            return;
        }

        // The code that calls it is in a journal aggregate: a grain that derives from JournaledAggregate, or a type
        // nested in one. JournaledAggregate itself raises for Execute.
        for (var type = context.ContainingSymbol.ContainingType; type is not null; type = type.ContainingType)
        {
            if (GrainModelBuilder.FindJournaledAggregate(type, journaledAggregate) is not null)
            {
                context.ReportDiagnostic(Diagnostic.Create(
                    CairnDiagnostics.RaisePastExecute,
                    context.Operation.Syntax.GetLocation(),
                    type.Name,
                    method.Name));
                return;
            }
        }
    }
}
