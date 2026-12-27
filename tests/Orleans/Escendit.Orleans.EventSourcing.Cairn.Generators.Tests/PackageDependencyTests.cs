// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Generators.Tests;

using Xunit;

/// <summary>
/// Tests that the generator is a build-time part of the core package only.
/// </summary>
public class PackageDependencyTests
{
    /// <summary>
    /// The core package's assembly references neither the generator nor Roslyn: they run in the compiler, and the
    /// package carries the generator under <c>analyzers/dotnet/cs</c>, not as a dependency.
    /// </summary>
    [Fact]
    public void GivenTheCorePackageWhenReadingItsReferencesThenNeitherTheGeneratorNorRoslynIsAmongThem()
    {
        var references = typeof(JournaledAggregate<,>).Assembly.GetReferencedAssemblies().Select(name => name.Name);

        Assert.DoesNotContain(
            references,
            name => name is not null
                && (name.StartsWith("Microsoft.CodeAnalysis", StringComparison.Ordinal)
                    || name == typeof(ApplyGenerator).Assembly.GetName().Name));
    }
}
