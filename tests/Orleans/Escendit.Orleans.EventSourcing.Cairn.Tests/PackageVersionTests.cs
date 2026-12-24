// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Tests;

using System.Reflection;
using Escendit.Orleans.EventSourcing.Cairn.Testing.Versioning;
using Xunit;

/// <summary>
/// Tests that each journal package is versioned after the Orleans version it's built against (see
/// Directory.Build.props). The relay's packages are checked in their own unit test projects.
/// </summary>
public class PackageVersionTests
{
    /// <summary>
    /// Gets the assembly names of the journal packages.
    /// </summary>
    /// <value>The assembly name of each journal package.</value>
    public static TheoryData<string> Packages { get; } = new()
    {
        "Escendit.Orleans.EventSourcing.Cairn",
        "Escendit.Orleans.EventSourcing.Cairn.PostgreSQL",
        "Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Migrations",
    };

    /// <summary>
    /// The package version is the Orleans version, or a revision of it.
    /// </summary>
    /// <param name="assemblyName">The assembly name of the package.</param>
    [Theory]
    [MemberData(nameof(Packages))]
    public void GivenPackageWhenReadingItsVersionThenIsOrleansVersionOrARevisionOfIt(string assemblyName)
    {
        var orleansVersion = PackageVersion.Of(typeof(global::Orleans.EventSourcing.JournaledGrain<,>).Assembly);
        var packageVersion = PackageVersion.Of(Assembly.Load(new AssemblyName(assemblyName)));

        Assert.NotNull(orleansVersion);
        Assert.NotNull(packageVersion);
        Assert.True(
            PackageVersion.IsOrleansVersionOrARevisionOfIt(packageVersion, orleansVersion),
            $"Expected {assemblyName} {packageVersion} to be Orleans {orleansVersion} or a revision of it.");
    }
}
