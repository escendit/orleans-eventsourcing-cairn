// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Relay.PostgreSQL.Tests;

using System.Reflection;
using Escendit.Orleans.EventSourcing.Cairn.Testing.Versioning;
using Xunit;

/// <summary>
/// Tests that the relay's PostgreSQL package is versioned after the Orleans version it's built against (see
/// Directory.Build.props).
/// </summary>
public class PackageVersionTests
{
    /// <summary>
    /// The package version is the Orleans version, or a revision of it.
    /// </summary>
    [Fact]
    public void GivenPackageWhenReadingItsVersionThenIsOrleansVersionOrARevisionOfIt()
    {
        // By name: the package and Orleans' streaming assembly, which the relay is built against.
        var packageVersion = PackageVersion.Of(Assembly.Load(new AssemblyName("Escendit.Orleans.EventSourcing.Cairn.Relay.PostgreSQL")));
        var orleansVersion = PackageVersion.Of(Assembly.Load(new AssemblyName("Orleans.Streaming")));

        Assert.NotNull(packageVersion);
        Assert.NotNull(orleansVersion);
        Assert.True(
            PackageVersion.IsOrleansVersionOrARevisionOfIt(packageVersion, orleansVersion),
            $"Expected Escendit.Orleans.EventSourcing.Cairn.Relay.PostgreSQL {packageVersion} to be Orleans {orleansVersion} or a revision of it.");
    }
}
