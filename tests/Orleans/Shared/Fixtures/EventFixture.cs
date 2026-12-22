// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Testing.Fixtures;

using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Escendit.Orleans.EventSourcing.Cairn.Journal;

/// <summary>
/// One committed event fixture: a stored journal row of one event version, as it was read back from the journal.
/// </summary>
/// <remarks>
/// Fixtures live in <c>Fixtures/Events/&lt;aggregate-type&gt;/&lt;type&gt;.&lt;minor&gt;.json</c> and are never edited
/// (see <c>docs/agents/testing.md</c>). Loading one checks its file name against its <c>type</c> and the minor in its
/// <c>dataschema</c>, so a misnamed fixture fails the tests.
/// </remarks>
/// <param name="FileName">The fixture's file name, such as <c>com.example.sales.order.placed.v1.0.json</c>.</param>
/// <param name="Stream">The stream the row belongs to.</param>
/// <param name="Recorded">The row, as the journal store reads it.</param>
public sealed partial record EventFixture(string FileName, JournalStreamId Stream, RecordedJournalEvent Recorded)
{
    /// <summary>
    /// Loads one fixture of an aggregate type.
    /// </summary>
    /// <param name="aggregateType">The aggregate type, such as <c>sales.order</c>.</param>
    /// <param name="fileName">The fixture's file name.</param>
    /// <returns>The fixture.</returns>
    public static EventFixture Load(string aggregateType, string fileName) =>
        Read(aggregateType, Path.Combine(Directory(aggregateType), fileName));

    /// <summary>
    /// Loads every fixture of an aggregate type, in stream and version order.
    /// </summary>
    /// <param name="aggregateType">The aggregate type, such as <c>sales.order</c>.</param>
    /// <returns>The fixtures.</returns>
    public static IReadOnlyList<EventFixture> LoadAll(string aggregateType) =>
        [
            .. System.IO.Directory.EnumerateFiles(Directory(aggregateType), "*.json")
                .Select(path => Read(aggregateType, path))
                .OrderBy(fixture => fixture.Stream.AggregateId, StringComparer.Ordinal)
                .ThenBy(fixture => fixture.Recorded.Version),
        ];

    [GeneratedRegex(@"/v(?<major>[1-9][0-9]*)\.(?<minor>0|[1-9][0-9]*)\.json$", RegexOptions.CultureInvariant)]
    private static partial Regex DataSchemaVersion();

    private static string Directory(string aggregateType) =>
        Path.Combine(AppContext.BaseDirectory, "Fixtures", "Events", aggregateType);

    private static EventFixture Read(string aggregateType, string path)
    {
        using var document = JsonDocument.Parse(File.ReadAllBytes(path));
        var row = document.RootElement;
        var @event = new JournalEvent
        {
            Id = Guid.Parse(Text(row, "id")),
            Source = Text(row, "source"),
            Type = Text(row, "type"),
            DataContentType = Text(row, "datacontenttype"),
            DataSchema = OptionalText(row, "dataschema"),
            PartitionKey = OptionalText(row, "partitionkey"),
            Data = OptionalText(row, "data") is { } data ? Encoding.UTF8.GetBytes(data) : null,
            DataRef = OptionalText(row, "dataref"),
            CorrelationId = OptionalText(row, "correlationid") is { } correlationId ? Guid.Parse(correlationId) : null,
            CausationId = OptionalText(row, "causationid") is { } causationId ? Guid.Parse(causationId) : null,
            TraceParent = OptionalText(row, "traceparent"),
            TraceState = OptionalText(row, "tracestate"),
            AuthType = Text(row, "authtype"),
            AuthId = Text(row, "authid"),
            OccurredAt = Time(row, "occurred_at"),
            RaisedAt = Time(row, "raised_at"),
        };
        var fixture = new EventFixture(
            Path.GetFileName(path),
            new JournalStreamId(aggregateType, Text(row, "organization"), Text(row, "aggregate_id")),
            new RecordedJournalEvent(row.GetProperty("version").GetInt32(), @event, Time(row, "recorded_at")));
        CheckFileName(fixture);
        return fixture;
    }

    // The file name is the type, which ends in the major, then the minor from the dataschema.
    private static void CheckFileName(EventFixture fixture)
    {
        var @event = fixture.Recorded.Event;
        var version = DataSchemaVersion().Match(@event.DataSchema ?? string.Empty);
        if (!version.Success || !@event.Type.EndsWith($".v{version.Groups["major"].Value}", StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"The fixture {fixture.FileName} has the type {@event.Type} and the dataschema {@event.DataSchema}, "
                + "whose major and minor don't match.");
        }

        var expected = $"{@event.Type}.{version.Groups["minor"].Value}.json";
        if (!string.Equals(fixture.FileName, expected, StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"The fixture {fixture.FileName} must be named {expected}.");
        }
    }

    private static string Text(JsonElement row, string column) =>
        OptionalText(row, column) ?? throw new InvalidOperationException($"The fixture has no {column}.");

    private static string? OptionalText(JsonElement row, string column) => row.GetProperty(column).GetString();

    private static DateTimeOffset Time(JsonElement row, string column) =>
        DateTimeOffset.Parse(Text(row, column), CultureInfo.InvariantCulture, DateTimeStyles.None);
}
