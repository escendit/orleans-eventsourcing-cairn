// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Relay.Nats.Tests.Fixtures;

using System.Globalization;
using System.Text;
using System.Text.Json;
using Xunit;

/// <summary>
/// The committed event fixtures, read as the relay reads a stored row: as a <see cref="RelayedEvent"/>, without the
/// core package.
/// </summary>
/// <remarks>
/// The fixtures are the core unit tests' (<c>Fixtures/Events/&lt;aggregate-type&gt;/&lt;type&gt;.&lt;minor&gt;.json</c>),
/// linked into this project's output, and never edited (see <c>docs/agents/testing.md</c>). The core's own loader
/// checks their names.
/// </remarks>
internal static class RelayedEventFixture
{
    /// <summary>
    /// The type prefix of every fixture's type.
    /// </summary>
    public const string TypePrefix = "com.example.";

    /// <summary>
    /// Gets every fixture, by its path below <c>Fixtures/Events</c>, such as
    /// <c>sales.order/com.example.sales.order.placed.v1.0.json</c>.
    /// </summary>
    /// <value>The fixtures' paths.</value>
    public static TheoryData<string> All =>
        [
            .. Directory.EnumerateFiles(Root, "*.json", SearchOption.AllDirectories)
                .Select(path => Path.GetRelativePath(Root, path).Replace('\\', '/'))
                .Order(StringComparer.Ordinal),
        ];

    private static string Root => Path.Combine(AppContext.BaseDirectory, "Fixtures", "Events");

    /// <summary>
    /// Loads one fixture as a relayed event.
    /// </summary>
    /// <param name="fixture">The fixture's path below <c>Fixtures/Events</c>, as in <see cref="All"/>.</param>
    /// <returns>The relayed event, and the fixture's row.</returns>
    public static (RelayedEvent Event, JsonElement Row) Load(string fixture)
    {
        ArgumentNullException.ThrowIfNull(fixture);
        var aggregateType = fixture[..fixture.IndexOf('/', StringComparison.Ordinal)];
        using var document = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(Root, fixture)));
        var row = document.RootElement.Clone();
        var relayedEvent = new RelayedEvent
        {
            Id = Guid.Parse(Text(row, "id")),
            Source = Text(row, "source"),
            Type = Text(row, "type"),
            Subject = Text(row, "aggregate_id"),
            Time = Time(row, "occurred_at"),
            DataContentType = Text(row, "datacontenttype"),
            DataSchema = OptionalText(row, "dataschema"),
            Data = OptionalText(row, "data") is { } data ? Encoding.UTF8.GetBytes(data) : null,
            DataRef = OptionalText(row, "dataref"),
            PartitionKey = OptionalText(row, "partitionkey"),
            CorrelationId = OptionalText(row, "correlationid") is { } correlationId ? Guid.Parse(correlationId) : null,
            CausationId = OptionalText(row, "causationid") is { } causationId ? Guid.Parse(causationId) : null,
            TraceParent = OptionalText(row, "traceparent"),
            TraceState = OptionalText(row, "tracestate"),
            AuthType = Text(row, "authtype"),
            AuthId = Text(row, "authid"),
            RaisedAt = Time(row, "raised_at"),
            RecordedAt = Time(row, "recorded_at"),
            Organization = Text(row, "organization"),
            AggregateType = aggregateType,
            AggregateVersion = row.GetProperty("version").GetInt32(),
        };
        return (relayedEvent, row);
    }

    /// <summary>
    /// Returns a valid relayed event that isn't a fixture, for a test to change one attribute of.
    /// </summary>
    /// <returns>The event: <c>com.example.sales.order.placed.v1</c> of <c>org-01/order-12345</c>.</returns>
    public static RelayedEvent Valid() => new()
    {
        Id = Guid.Parse("0194a3b2-6c00-7000-8000-0000000000a1"),
        Source = "urn:example:sales",
        Type = "com.example.sales.order.placed.v1",
        Subject = "order-12345",
        Time = new DateTimeOffset(2026, 12, 28, 10, 0, 0, TimeSpan.Zero),
        DataContentType = "application/json",
        DataSchema = "https://example.com/schemas/sales/order/placed/v1.0.json",
        Data = """{"amount":1}"""u8.ToArray(),
        AuthType = "app_user",
        AuthId = "user-01",
        RaisedAt = new DateTimeOffset(2026, 12, 28, 10, 0, 1, TimeSpan.Zero),
        RecordedAt = new DateTimeOffset(2026, 12, 28, 10, 0, 2, TimeSpan.Zero),
        Organization = "org-01",
        AggregateType = "sales.order",
        AggregateVersion = 1,
    };

    private static string Text(JsonElement row, string column) =>
        OptionalText(row, column) ?? throw new InvalidOperationException($"The fixture has no {column}.");

    private static string? OptionalText(JsonElement row, string column) => row.GetProperty(column).GetString();

    private static DateTimeOffset Time(JsonElement row, string column) =>
        DateTimeOffset.Parse(Text(row, column), CultureInfo.InvariantCulture, DateTimeStyles.None);
}
