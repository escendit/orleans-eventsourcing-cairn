// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Tests.Snapshots;

using System.Text.Json.Serialization.Metadata;
using Escendit.Orleans.EventSourcing.Cairn.Snapshots;
using Escendit.Orleans.EventSourcing.Cairn.Tests.Snapshots.Contracts;
using Xunit;

/// <summary>
/// Tests <see cref="StateContractHash"/>: the hash of a state's JSON contract changes when the JSON does, and only
/// then.
/// </summary>
public class StateContractHashTests
{
    /// <summary>
    /// Gets contracts whose JSON differs from <see cref="PlainState"/>'s, by what changed.
    /// </summary>
    /// <value>The changed contracts.</value>
    public static TheoryData<string> ChangedContracts { get; } = ["renamed", "added", "retyped"];

    /// <summary>
    /// The hash is a SHA-256, written as 64 lowercase hexadecimal digits, and the same every time.
    /// </summary>
    [Fact]
    public void GivenAContractWhenHashingTwiceThenTheHashIsTheSameSha256()
    {
        var first = StateContractHash.Compute(ContractJson.Default.PlainState);
        var second = StateContractHash.Compute(ContractJson.Default.PlainState);

        Assert.Equal(first, second);
        Assert.Matches("^[0-9a-f]{64}$", first);
    }

    /// <summary>
    /// A property renamed in C#, with its JSON name kept, leaves the JSON and the hash as they were.
    /// </summary>
    [Fact]
    public void GivenAPropertyRenamedInCSharpOnlyWhenHashingThenTheHashIsUnchanged()
    {
        Assert.Equal(
            StateContractHash.Compute(ContractJson.Default.PlainState),
            StateContractHash.Compute(ContractJson.Default.CSharpRenamedState));
    }

    /// <summary>
    /// A property renamed in JSON, added, removed, or retyped changes the hash.
    /// </summary>
    /// <param name="change">What changed.</param>
    [Theory]
    [MemberData(nameof(ChangedContracts))]
    public void GivenAChangedContractWhenHashingThenTheHashChanges(string change)
    {
        JsonTypeInfo changed = change switch
        {
            "renamed" => ContractJson.Default.JsonRenamedState,
            "added" => ContractJson.Default.AddedState,
            _ => ContractJson.Default.RetypedState,
        };

        Assert.NotEqual(
            StateContractHash.Compute(ContractJson.Default.PlainState),
            StateContractHash.Compute(changed));
    }

    /// <summary>
    /// A new derived type, or a changed discriminator, changes the hash of a polymorphic type.
    /// </summary>
    [Fact]
    public void GivenAPolymorphicContractWhenADerivedTypeOrDiscriminatorChangesThenTheHashChanges()
    {
        var shape = StateContractHash.Compute(ContractJson.Default.IShape);

        Assert.NotEqual(shape, StateContractHash.Compute(ContractJson.Default.IShapeWithSquare));
        Assert.NotEqual(shape, StateContractHash.Compute(ContractJson.Default.IShapeRenamed));
    }

    /// <summary>
    /// An enum member renumbered, with its name kept, changes the JSON, which stores the number, and so the hash.
    /// </summary>
    [Fact]
    public void GivenAnEnumMemberRenumberedWhenHashingThenTheHashChanges()
    {
        Assert.NotEqual(
            StateContractHash.Compute(ContractJson.Default.PriorityState),
            StateContractHash.Compute(ContractJson.Default.RenumberedPriorityState));
    }

    /// <summary>
    /// A state that reaches itself, directly and through a collection, is hashed without walking it forever.
    /// </summary>
    [Fact]
    public void GivenASelfReferencingContractWhenHashingThenTheHashIsComputed()
    {
        Assert.Matches("^[0-9a-f]{64}$", StateContractHash.Compute(ContractJson.Default.NodeState));
    }
}
