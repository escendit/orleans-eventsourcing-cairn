// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn;

/// <summary>
/// Names the aggregate type a journaled grain stores its events under, such as <c>sales.order</c>, so that renaming
/// the grain class never changes stored data.
/// </summary>
/// <remarks>
/// The name must not be empty and must hold no white space, and no two grains may use the same one. These are checked
/// when the silo starts, not here, so that every problem is reported at once.
/// </remarks>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
public sealed class AggregateAttribute : Attribute
{
    /// <summary>
    /// Initializes a new instance of the <see cref="AggregateAttribute"/> class.
    /// </summary>
    /// <param name="name">The aggregate type, such as <c>sales.order</c>.</param>
    public AggregateAttribute(string name)
    {
        Name = name;
    }

    /// <summary>
    /// Gets the aggregate type.
    /// </summary>
    /// <value>The aggregate type, such as <c>sales.order</c>.</value>
    public string Name { get; }
}
