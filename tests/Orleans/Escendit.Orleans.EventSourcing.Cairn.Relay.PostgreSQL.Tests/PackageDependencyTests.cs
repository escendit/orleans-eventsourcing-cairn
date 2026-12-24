// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Relay.PostgreSQL.Tests;

using System.Reflection;
using Xunit;

/// <summary>
/// Tests that the relay's PostgreSQL package depends on neither the core package nor the silo's journal store: it
/// shares their table name rules as source, never as a dependency (ADR 0007).
/// </summary>
public class PackageDependencyTests
{
    /// <summary>
    /// Gets the assembly names of the packages the relay's PostgreSQL package must not depend on.
    /// </summary>
    /// <value>The assembly name of each package.</value>
    public static TheoryData<string> SiloPackages { get; } = new()
    {
        "Escendit.Orleans.EventSourcing.Cairn",
        "Escendit.Orleans.EventSourcing.Cairn.PostgreSQL",
    };

    /// <summary>
    /// A silo package isn't among the dependencies of the relay's PostgreSQL package, so it can't be loaded beside it.
    /// </summary>
    /// <param name="assemblyName">The assembly name of the silo package.</param>
    [Theory]
    [MemberData(nameof(SiloPackages))]
    public void GivenRelayPostgreSqlPackageWhenLoadingASiloPackageThenItIsNotFound(string assemblyName)
    {
        // The package's own assembly is loaded first, so a dependency of it would be resolvable here.
        _ = Assembly.Load(new AssemblyName("Escendit.Orleans.EventSourcing.Cairn.Relay.PostgreSQL"));

        Assert.Throws<FileNotFoundException>(() => Assembly.Load(new AssemblyName(assemblyName)));
    }
}
