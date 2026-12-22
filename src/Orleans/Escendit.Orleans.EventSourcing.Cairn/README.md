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
[LogConsistencyProvider(ProviderName = "Journal")]
public sealed class OrderGrain : JournaledAggregate<OrderState, OrderEvent>, IOrderGrain
{
    public Task Place(PlaceOrder command) =>
        Execute(state => state.Placed ? throw new OrderAlreadyPlacedException() : [new OrderPlaced(command.Amount, command.Currency)]);

    protected override void Apply(OrderState state, OrderEvent domainEvent) { /* pure */ }
}

silo.AddCustomStorageBasedLogConsistencyProvider("Journal");
silo.AddEventJournal(options => options.Source = "/sales/order-service");
silo.Services.AddCairnPostgreSqlJournal();
silo.Services.AddJournalAggregate<OrderGrain>(a => a
    .Event(OrderJson.Default.OrderPlaced,
           type: "com.example.sales.order.placed.v2",
           dataschema: "https://example.com/schemas/sales/order/placed/v2.1.json")
    .Upcast<OrderPlacedV1, OrderPlaced>(OrderJson.Default.OrderPlacedV1, v1 => new OrderPlaced(v1.Amount, "EUR")));
```

Each major is a standalone type; only the upcasters chain them, one major per step. The registrations are checked
when the silo starts, and a problem stops it.

## Startup checks and health

When the silo starts, after the registrations, the journal of every grain under `CustomStorage` is checked through the
store's `IJournalValidator`, such as the one `AddCairnPostgreSqlJournal()` registers. It only reads.

- **Something missing stops the silo**: a journal table, its catalog row, a column, the `SELECT` or `INSERT` right, or
  a schema older than the build needs. The error names the aggregate type and what's missing.
- **Excess rights** of the store's role, such as `UPDATE`, `DELETE`, ownership, or superuser, follow
  `EventJournalOptions.PrivilegeCheck`: `Warn` (the default) logs a warning, `Fail` stops the silo, `Off` ignores
  them.
- **An aggregate type in the journal that the silo doesn't register** is a warning.
- **An unavailable journal**, such as a database that's still starting, is tried again after 1 second, then 2, 4, and
  so on up to 30, within `EventJournalOptions.StartupRetryTimeout` (1 minute by default; zero tries once). Other
  errors, such as a failed login, stop the silo at once.

Under `CustomStorage`, a journal store must be registered, or the silo stops. A store without a validator is used
unchecked, with a warning.

The outcome is the health check `cairn-journal`, tagged `startup` and `ready`: unhealthy until the checks have passed,
degraded when they passed with warnings, and healthy otherwise. It reports what the silo found when it started, and
doesn't query the journal on each probe. Map it to your probes as your host does, such as with
`app.MapHealthChecks("/healthz/ready", new() { Predicate = check => check.Tags.Contains("ready") })`.

## Aggregates

- **Keys** are `<organization>/<aggregate-id>`, such as `org-01/order-0001`. A key without an organization fails the
  activation. The organization holds no `/`; the aggregate id may.
- **Commands** run with `Execute`. The decision is pure: it returns the events to raise, or throws to reject the
  command. Events are raised conditionally. When another writer appended first, the state is reloaded and the
  decision runs again on it, up to `EventJournalOptions.MaxExecuteAttempts` times (3 by default); then the command
  throws `AggregateConflictException`.
- **`Apply`** folds an event into the state. It's pure, and never throws for an event that was raised.
- **Metadata** is created once, when an event is raised: its id (a UUIDv7, from `IJournalEventIdGenerator`), the time
  (from the silo's `TimeProvider`, in UTC microseconds), and, from `RequestContext`, the actor, the correlation and
  causation ids, and the trace context. The actor is required: set it with `JournalRequestContext.SetActor` before
  calling the grain, or the command is rejected. Orleans' activity propagation sets the trace context, which is
  optional: a value that can't be stored is dropped, and the command still runs.
- **Reading** upcasts every stored event and folds it with `Apply`. Orleans retries a failed read without end, so an
  event that can't be read (an unknown type, or an upcaster that throws) keeps the aggregate from activating; the
  startup checks catch most such causes before the silo starts. Events are checked before they're raised for the
  same reason: a command whose event can't be stored fails instead.
- **`AddEventJournal`** registers the options (`Source`, the CloudEvent source of the silo's events, is required),
  the system clock and UUIDv7 ids unless you registered your own, the startup checks, and the health check.

## Under LogStorage

The same grain runs when the provider is `LogStorage`: Orleans then keeps the whole log in grain storage and never
calls the journal. So upcasters don't run, the database isn't checked, and a long log gets slow to load. The events
must also be readable by the grain storage's serializer, which is JSON by default.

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
