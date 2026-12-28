// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Relay.Nats.Tests;

using System.Reflection;
using Xunit;

/// <summary>
/// Tests that the NATS publisher's package doesn't depend on the core package: the relay publishes events as stored
/// and never upcasts (ADR 0007, ADR 0012).
/// </summary>
public class PackageDependencyTests
{
    /// <summary>
    /// The core package isn't among the NATS publisher's dependencies, so it can't be loaded beside it.
    /// </summary>
    [Fact]
    public void GivenNatsPackageWhenLoadingTheCorePackageThenItIsNotFound()
    {
        // The package's own assembly is loaded first, so a dependency of it would be resolvable here.
        _ = Assembly.Load(new AssemblyName("Escendit.Orleans.EventSourcing.Cairn.Relay.Nats"));

        Assert.Throws<FileNotFoundException>(() => Assembly.Load(new AssemblyName("Escendit.Orleans.EventSourcing.Cairn")));
    }
}
