// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Generators.Tests;

using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Xunit;

/// <summary>
/// Compiles sources in memory, against the framework and the core package, and runs the generator or the analyzer on
/// them.
/// </summary>
internal static class Compile
{
    /// <summary>
    /// The usings every test source starts with.
    /// </summary>
    public const string Usings = """
        using System;
        using Escendit.Orleans.EventSourcing.Cairn;
        """;

    private static readonly CSharpParseOptions ParseOptions = new(LanguageVersion.Latest);

    private static readonly Lazy<ImmutableArray<MetadataReference>> References = new(LoadReferences);

    /// <summary>
    /// Compiles sources into a library.
    /// </summary>
    /// <param name="name">The assembly's name.</param>
    /// <param name="sources">The sources.</param>
    /// <param name="references">More references, such as another compiled library.</param>
    /// <returns>The compilation.</returns>
    public static CSharpCompilation Library(string name, IEnumerable<string> sources, params MetadataReference[] references) =>
        CSharpCompilation.Create(
            name,
            sources.Select((source, index) => CSharpSyntaxTree.ParseText(
                Usings + Environment.NewLine + source,
                ParseOptions,
                path: $"{name}{index}.cs")),
            References.Value.AddRange(references),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));

    /// <summary>
    /// Compiles a library into a reference, as another project's assembly would be.
    /// </summary>
    /// <param name="compilation">The library.</param>
    /// <returns>The reference.</returns>
    public static MetadataReference ToReference(CSharpCompilation compilation)
    {
        using var image = new MemoryStream();
        var result = compilation.Emit(image);
        Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
        return MetadataReference.CreateFromImage(image.ToArray());
    }

    /// <summary>
    /// Runs the generator on sources.
    /// </summary>
    /// <param name="sources">The sources.</param>
    /// <returns>What it generated and reported, and the errors of the result.</returns>
    public static GeneratorRun Generate(params string[] sources) => Generate(Library("Grains", sources));

    /// <summary>
    /// Runs the generator on a compilation.
    /// </summary>
    /// <param name="compilation">The compilation.</param>
    /// <returns>What it generated and reported, and the errors of the result.</returns>
    public static GeneratorRun Generate(CSharpCompilation compilation)
    {
        var driver = Driver().RunGeneratorsAndUpdateCompilation(compilation, out var output, out var diagnostics);
        var result = driver.GetRunResult();
        return new GeneratorRun(
            diagnostics,
            result.GeneratedTrees.ToImmutableDictionary(
                tree => Path.GetFileName(tree.FilePath),
                tree => tree.GetText(TestContext.Current.CancellationToken).ToString()),
            [.. output.GetDiagnostics(TestContext.Current.CancellationToken).Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)]);
    }

    /// <summary>
    /// Creates a driver of the generator that tracks its steps.
    /// </summary>
    /// <returns>The driver.</returns>
    public static GeneratorDriver Driver() =>
        CSharpGeneratorDriver.Create(
            [new ApplyGenerator().AsSourceGenerator()],
            parseOptions: ParseOptions,
            driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, trackIncrementalGeneratorSteps: true));

    /// <summary>
    /// Runs the analyzer on sources.
    /// </summary>
    /// <param name="sources">The sources.</param>
    /// <returns>The analyzer's diagnostics.</returns>
    public static async Task<ImmutableArray<Diagnostic>> AnalyzeAsync(params string[] sources)
    {
        var compilation = Library("Grains", sources);
        var errors = compilation.GetDiagnostics(TestContext.Current.CancellationToken)
            .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error && diagnostic.Id != "CS0534");
        Assert.Empty(errors);
        return await compilation
            .WithAnalyzers([new RaiseAnalyzer()])
            .GetAnalyzerDiagnosticsAsync(TestContext.Current.CancellationToken);
    }

    // The framework's assemblies, and every assembly next to the tests: the core package and what it depends on.
    private static ImmutableArray<MetadataReference> LoadReferences()
    {
        var platform = ((string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") ?? string.Empty)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);
        var local = Directory.GetFiles(AppContext.BaseDirectory, "*.dll");
        return
        [
            .. platform.Concat(local)
                .DistinctBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
                .Where(IsAssembly)
                .Select(path => (MetadataReference)MetadataReference.CreateFromFile(path)),
        ];
    }

    private static bool IsAssembly(string path)
    {
        try
        {
            _ = System.Reflection.AssemblyName.GetAssemblyName(path);
            return true;
        }
        catch (BadImageFormatException)
        {
            return false;
        }
    }
}
