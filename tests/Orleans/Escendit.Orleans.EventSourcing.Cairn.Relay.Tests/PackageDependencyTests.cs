// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Relay.Tests;

using System.Reflection;
using Xunit;

/// <summary>
/// Tests that the relay package doesn't depend on the core package: the relay publishes events as stored and never
/// upcasts (ADR 0007).
/// </summary>
public class PackageDependencyTests
{
    /// <summary>
    /// The core package isn't among the relay's dependencies, so it can't be loaded beside it.
    /// </summary>
    [Fact]
    public void GivenRelayPackageWhenLoadingTheCorePackageThenItIsNotFound()
    {
        // The relay's own assembly is loaded first, so a dependency of it would be resolvable here.
        _ = Assembly.Load(new AssemblyName("Escendit.Orleans.EventSourcing.Cairn.Relay"));

        Assert.Throws<FileNotFoundException>(() => Assembly.Load(new AssemblyName("Escendit.Orleans.EventSourcing.Cairn")));
    }
}
