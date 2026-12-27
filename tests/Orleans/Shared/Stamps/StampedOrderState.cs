// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Testing.Stamps;

using System.Text.Json.Serialization;
using global::Orleans;

/// <summary>
/// The state of a stamped order: it records the metadata of the events it folds, through each form of <c>Apply</c>: an
/// event in its envelope, an event on its own, and every event of a middle level of the hierarchy in its envelope.
/// </summary>
[GenerateSerializer]
[Alias("cairn.testing.stamps.state")]
public sealed class StampedOrderState
{
    /// <summary>
    /// Gets or sets the metadata of the event that placed the order.
    /// </summary>
    /// <value>The metadata, or <see langword="null"/> before the order is placed.</value>
    [Id(0)]
    [JsonPropertyName("placed")]
    public Stamp? Placed { get; set; }

    /// <summary>
    /// Gets or sets the order's amount.
    /// </summary>
    /// <value>The amount.</value>
    [Id(1)]
    [JsonPropertyName("amount")]
    public decimal Amount { get; set; }

    /// <summary>
    /// Gets or sets the order's notes, in order.
    /// </summary>
    /// <value>The notes.</value>
    [Id(2)]
    [JsonPropertyName("notes")]
    public IReadOnlyList<string> Notes { get; set; } = [];

    /// <summary>
    /// Gets or sets the quantity on each line.
    /// </summary>
    /// <value>The quantities, by stock-keeping unit.</value>
    [Id(3)]
    [JsonPropertyName("lines")]
    public IReadOnlyDictionary<string, int> Lines { get; set; } = new Dictionary<string, int>();

    /// <summary>
    /// Gets or sets the metadata of every line event, in order.
    /// </summary>
    /// <value>The metadata.</value>
    [Id(4)]
    [JsonPropertyName("lineStamps")]
    public IReadOnlyList<Stamp> LineStamps { get; set; } = [];

    /// <summary>
    /// Folds the event that placed the order, in its envelope.
    /// </summary>
    /// <param name="placed">The event, in its envelope.</param>
    public void Apply(IJournalEnvelope<StampedOrderPlaced> placed)
    {
        ArgumentNullException.ThrowIfNull(placed);
        Placed = Stamp.Of(placed);
        Amount = placed.Data.Amount;
    }

    /// <summary>
    /// Folds a note, without its envelope.
    /// </summary>
    /// <param name="noted">The event.</param>
    public void Apply(StampedOrderNoted noted)
    {
        ArgumentNullException.ThrowIfNull(noted);
        Notes = [.. Notes, noted.Note];
    }

    /// <summary>
    /// Folds every line event, in its envelope: the middle level of the hierarchy.
    /// </summary>
    /// <param name="line">The event, in its envelope.</param>
    public void Apply(IJournalEnvelope<StampedLineEvent> line)
    {
        ArgumentNullException.ThrowIfNull(line);
        var lines = new Dictionary<string, int>(Lines, StringComparer.Ordinal);
        switch (line.Data)
        {
            case StampedLineAdded added:
                lines[added.Sku] = lines.GetValueOrDefault(added.Sku) + added.Quantity;
                break;
            case StampedLineRemoved removed:
                lines.Remove(removed.Sku);
                break;
        }

        Lines = lines;
        LineStamps = [.. LineStamps, Stamp.Of(line)];
    }
}
