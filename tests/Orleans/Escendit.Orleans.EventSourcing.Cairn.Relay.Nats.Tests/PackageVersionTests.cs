// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Relay.Nats.Tests;

using System.Reflection;
using Escendit.Orleans.EventSourcing.Cairn.Testing.Versioning;
using Xunit;

/// <summary>
/// Tests that the NATS publisher's package is versioned after the Orleans version it's built against (see
/// Directory.Build.props), as the stream provider it publishes through is.
/// </summary>
public class PackageVersionTests
{
    /// <summary>
    /// The package version is the Orleans version, or a revision of it.
    /// </summary>
    [Fact]
    public void GivenPackageWhenReadingItsVersionThenIsOrleansVersionOrARevisionOfIt()
    {
        // By name: the package and Orleans' streaming assembly, which the publisher is built against.
        var packageVersion = PackageVersion.Of(Assembly.Load(new AssemblyName("Escendit.Orleans.EventSourcing.Cairn.Relay.Nats")));
        var orleansVersion = PackageVersion.Of(Assembly.Load(new AssemblyName("Orleans.Streaming")));

        Assert.NotNull(packageVersion);
        Assert.NotNull(orleansVersion);
        Assert.True(
            PackageVersion.IsOrleansVersionOrARevisionOfIt(packageVersion, orleansVersion),
            $"Expected Escendit.Orleans.EventSourcing.Cairn.Relay.Nats {packageVersion} to be Orleans {orleansVersion} or a revision of it.");
    }

    /// <summary>
    /// The NATS stream provider the publisher writes through is built against the same Orleans version.
    /// </summary>
    [Fact]
    public void GivenStreamProviderWhenReadingItsVersionThenIsOrleansVersionOrARevisionOfIt()
    {
        var providerVersion = PackageVersion.Of(Assembly.Load(new AssemblyName("Escendit.Orleans.Streaming.Nats")));
        var orleansVersion = PackageVersion.Of(Assembly.Load(new AssemblyName("Orleans.Streaming")));

        Assert.NotNull(providerVersion);
        Assert.NotNull(orleansVersion);
        Assert.True(
            PackageVersion.IsOrleansVersionOrARevisionOfIt(providerVersion, orleansVersion),
            $"Expected Escendit.Orleans.Streaming.Nats {providerVersion} to be Orleans {orleansVersion} or a revision of it.");
    }
}
