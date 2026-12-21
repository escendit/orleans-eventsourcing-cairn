# Escendit.Orleans.EventSourcing.Cairn

An event journal for Orleans `JournaledGrain`s, used through the `CustomStorage` log-consistency provider. Events are
stored as CloudEvents, and upcasters bring old event versions up to date when they're read.

This package holds the grain base class, the upcaster pipeline, and the Orleans wiring. The journal store is in
`Escendit.Orleans.EventSourcing.Cairn.PostgreSQL`, and its migrations in
`Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Migrations`.

Each grain registers how its events are stored, and the upcasters that bring older majors up to date. Every event
implements `IJournalEvent`: the current ones through the grain's event base type, and older majors on their own,
since they're only read and upcast, never raised.

```csharp
public abstract record OrderEvent : IJournalEvent;
public sealed record OrderPlaced(
    [property: JsonPropertyName("amount")] decimal Amount,
    [property: JsonPropertyName("currency")] string Currency) : OrderEvent;
public sealed record OrderPlacedV1([property: JsonPropertyName("amount")] decimal Amount) : IJournalEvent;

[JsonSourceGenerationOptions(
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    UseStringEnumConverter = true,
    RespectRequiredConstructorParameters = true,
    RespectNullableAnnotations = true)]
[JsonSerializable(typeof(OrderPlaced))]
[JsonSerializable(typeof(OrderPlacedV1))]
public sealed partial class OrderJson : JsonSerializerContext;

[Aggregate("sales.order")]
public sealed class OrderGrain : JournaledGrain<OrderState, OrderEvent> { /* … */ }

silo.Services.AddJournalAggregate<OrderGrain>(a => a
    .Event(OrderJson.Default.OrderPlaced,
           type: "com.example.sales.order.placed.v2",
           dataschema: "https://example.com/schemas/sales/order/placed/v2.1.json")
    .Upcast<OrderPlacedV1, OrderPlaced>(OrderJson.Default.OrderPlacedV1, v1 => new OrderPlaced(v1.Amount, "EUR")));
```

Each major is a standalone type; only the upcasters chain them, one major per step. The registrations are checked
when the silo starts, and a problem stops it.

## JSON for stored events

Stored events are never rewritten, so an event's JSON is a format that must still read years later. Cairn passes it
to your `JsonTypeInfo` as it is, and doesn't enforce these rules, but they keep old events readable:

- **Name every property explicitly** with `[JsonPropertyName]`, and don't rely on a naming policy. Renaming a C#
  property then changes nothing stored. Never change a stored name: that's a new major, with an upcaster.
- **Respect required values:** turn on `RespectRequiredConstructorParameters` and `RespectNullableAnnotations`.
  Without them, a stored event that misses a required value reads with defaults, such as a `null` currency, instead
  of failing. A property added in a minor version needs a default, such as `string? Reference = null`, so older
  minors still read.
- **Leave out nulls only:** use `DefaultIgnoreCondition = WhenWritingNull`, not `WhenWritingDefault`, which would
  drop a real `0` or `false` that a required value then misses on reading.
- **Write enums as names** with `UseStringEnumConverter`, so reordering members never changes what a stored event
  means. Never rename a member that's been stored.
- **Ignore unknown properties**, the default. Don't set `UnmappedMemberHandling = Disallow`: during a rolling
  deployment, an older build may read an event written in a newer minor.
- **Store only data:** no object references (`ReferenceHandler.Preserve` writes `$id` and `$ref`), no services or
  entities. Prefer `DateTimeOffset` to `DateTime`, or NodaTime types such as `Instant` with their System.Text.Json
  converters.

See the [repository](https://github.com/escendit/orleans-eventsourcing-cairn) for the documentation.
