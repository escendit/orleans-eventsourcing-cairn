// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Tests;

using System.Reflection;
using System.Text.RegularExpressions;
using Xunit;

/// <summary>
/// Tests that every package is versioned after the Orleans version it's built against (see Directory.Build.props).
/// </summary>
public partial class PackageVersionTests
{
    /// <summary>
    /// Gets the assembly names of the packages.
    /// </summary>
    /// <value>The assembly name of each package.</value>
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
    public void Given_Package_When_ReadingItsVersion_Then_IsOrleansVersionOrARevisionOfIt(string assemblyName)
    {
        var orleansVersion = InformationalVersion(typeof(global::Orleans.EventSourcing.JournaledGrain<,>).Assembly);
        var packageVersion = InformationalVersion(Assembly.Load(new AssemblyName(assemblyName)));

        Assert.True(
            packageVersion == orleansVersion || packageVersion.StartsWith(orleansVersion + ".", StringComparison.Ordinal),
            $"Expected {assemblyName} {packageVersion} to be Orleans {orleansVersion} or a revision of it.");
    }

    /// <summary>
    /// Returns the version at the start of an assembly's informational version, without what follows it: a source
    /// revision after a '+' (ours), or a ". Commit Hash: ..." (Orleans).
    /// </summary>
    private static string InformationalVersion(Assembly assembly)
    {
        var version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        Assert.NotNull(version);
        var match = LeadingVersion().Match(version);
        Assert.True(match.Success, $"Expected {assembly.GetName().Name} to have a version, got '{version}'.");
        return match.Value;
    }

    [GeneratedRegex(@"^[0-9]+(\.[0-9]+)*", RegexOptions.CultureInvariant)]
    private static partial Regex LeadingVersion();
}
