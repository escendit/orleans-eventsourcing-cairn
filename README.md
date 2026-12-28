# Cairn

Cairn is an event journal for Orleans `JournaledGrain`s, used through the `CustomStorage` log-consistency provider, on
PostgreSQL. A grain derives from `JournaledAggregate<TState, TEvent>`, decides on its state, and raises events; Cairn
stores them as CloudEvents, one table per aggregate type, and reads them back, through upcasters that bring old event
versions up to date, when the grain activates.

- Appends with optimistic concurrency, and commands that run again on the current state after a conflict.
- Events stored as written, never rewritten, with an id, three times, the actor, and the trace context.
- Upcasters, one major version at a time, run on every read.
- Snapshots, opt-in per aggregate type, so an activation reads only the events after its latest snapshot.
- A relay that publishes the stored events to a broker, at least once and in order per stream, without ever skipping
  one. In development for version 2.
- Checks when the silo starts, a health check, and telemetry through `System.Diagnostics`.
- The same grain code runs under Orleans' `LogStorage` provider, without a database.

Cairn is licensed under the [Apache License 2.0](LICENSE). Version 1 is in release candidates: the first,
[`10.4.2-rc.1`](https://github.com/escendit/orleans-eventsourcing-cairn/releases/tag/v10.4.2-rc.1), is on nuget.org
(see [Installing](#installing)). How it's built, and why, is in the [design](docs/design.md), and how to move from
version 1 is in [Upgrading from version 1](docs/upgrading.md).

## Contents

- [Packages](#packages)
- [Installing](#installing)
- [Verifying a package](#verifying-a-package)
- [Quick start](#quick-start)
- [Configuration](#configuration)
- [Database roles](#database-roles)
- [Startup checks and health](#startup-checks-and-health)
- [Telemetry](#telemetry)
- [For grain authors](#for-grain-authors)
- [Running the relay](#running-the-relay)
- [Erasing an organization](#erasing-an-organization)
- [Limits](#limits)
- [Versioning](#versioning)
- [Upgrading from version 1](docs/upgrading.md)
- [Design, decisions, and benchmarks](#design-decisions-and-benchmarks)
- [Contributing](#contributing)
- [Security](#security)
- [Licence](#licence)

## Packages

| Package | What it holds | Reference it from |
| --- | --- | --- |
| `Escendit.Orleans.EventSourcing.Cairn` | `JournaledAggregate`, the event envelope, the event registry and upcasters, the Orleans wiring, the startup checks, the health check, and the telemetry. It brings the Cairn source generator and analyzer to the projects that reference it. | The grains and the silo. |
| `Escendit.Orleans.EventSourcing.Cairn.PostgreSQL` | The journal store, its startup checks, and the eraser, on Npgsql. | The silo. |
| `Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Migrations` | Cairn's FluentMigrator migrations, and `Create.JournalTable` for the application's migrations. | Whatever runs the application's migrations. |
| `Escendit.Orleans.EventSourcing.Cairn.Relay` | The relay, which publishes stored events to a broker: the relay loop, the publisher interface and the Orleans Streams publisher, the strategy abstraction, its health check, and its telemetry. It knows no database. In development for version 2. | The relay's host. |
| `Escendit.Orleans.EventSourcing.Cairn.Relay.PostgreSQL` | The relay's PostgreSQL provider: the transaction horizon strategy, its checkpoints and claims, and its startup checks. In development for version 2. | The relay's host. |
| `Escendit.Orleans.EventSourcing.Cairn.Relay.Nats` | The relay's NATS JetStream publisher, through the `Escendit.Orleans.Streaming.Nats` stream provider. In development for version 2. | The relay's host, to relay to NATS. |

The six packages share one version (see [Versioning](#versioning)).

## Installing

```sh
dotnet add package Escendit.Orleans.EventSourcing.Cairn --prerelease
dotnet add package Escendit.Orleans.EventSourcing.Cairn.PostgreSQL --prerelease
dotnet add package Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Migrations --prerelease
dotnet add package Escendit.Orleans.EventSourcing.Cairn.Relay --prerelease              # the relay, once released
dotnet add package Escendit.Orleans.EventSourcing.Cairn.Relay.PostgreSQL --prerelease
dotnet add package Escendit.Orleans.EventSourcing.Cairn.Relay.Nats --prerelease         # to relay to NATS JetStream
```

A release candidate is a NuGet prerelease: `dotnet add package` installs it only with `--prerelease`, or with an
explicit version such as `--version 10.4.2-rc.1`. Without either, it takes the latest stable version.

The six packages must have the same version, in every project that references them (see [Versioning](#versioning)).

## Verifying a package

Every release is built, packed, and attested by [`release.yml`](.github/workflows/release.yml), which attaches its
files to the GitHub release: for each package, the package `<id>.<version>.nupkg`, its symbol package
`<id>.<version>.snupkg`, and its CycloneDX SBOM `<id>.<version>.cdx.json`. Every one of these files has a build
provenance attestation, and each `.nupkg` also has an SBOM attestation that binds it to its own SBOM.

Download the files of a release by its tag, such as `v10.4.2-rc.1`. Always name the tag: without one, `gh` takes the
latest release, which is never a release candidate.

```sh
gh release download <tag> --repo escendit/orleans-eventsourcing-cairn
```

Verify the build provenance of a file, which checks that `release.yml` built it from that tag:

```sh
gh attestation verify <file> --repo escendit/orleans-eventsourcing-cairn \
  --signer-workflow escendit/orleans-eventsourcing-cairn/.github/workflows/release.yml \
  --source-ref refs/tags/<tag>
```

To verify the SBOM attestation of a `.nupkg`, run the same command with
`--predicate-type https://cyclonedx.org/bom`. For example, for the first package of `v10.4.2-rc.1`:

```sh
gh attestation verify Escendit.Orleans.EventSourcing.Cairn.10.4.2-rc.1.nupkg \
  --repo escendit/orleans-eventsourcing-cairn \
  --signer-workflow escendit/orleans-eventsourcing-cairn/.github/workflows/release.yml \
  --source-ref refs/tags/v10.4.2-rc.1 \
  --predicate-type https://cyclonedx.org/bom
```

Verify the files attached to the GitHub release, not a package downloaded from nuget.org. nuget.org adds its
repository signature to every package it serves, which changes the package's digest, so its `.nupkg` doesn't match
the attestations.

## Quick start

The example is an order, the aggregate type `sales.order`, in the organization `org-01`.

### 1. Migrate the database

Run Cairn's migrations first, in a FluentMigrator runner of their own: they create the `journals` schema, the catalog
`journals.aggregates`, the shared sequence `journals.position`, the view `journals.schema_version`, and the
`snapshots` schema, and keep their own version table (`public.cairn_version_info`). The migration that creates
`snapshots` fails if a schema of that name already exists: Cairn doesn't share it.

```csharp
using var cairn = new ServiceCollection()
    .AddFluentMigratorCore()
    .ConfigureRunner(runner => runner
        .AddPostgres()
        .WithGlobalConnectionString(migrationConnectionString)
        .AddCairnJournal())
    .BuildServiceProvider();
using (var scope = cairn.CreateScope())
{
    scope.ServiceProvider.GetRequiredService<IMigrationRunner>().MigrateUp();
}
```

Then, in the application's own migrations, create a journal table for each aggregate type, and grant it to the role
the silo runs as:

```csharp
[Migration(20270115093000)]
public sealed class M20270115093000CreateSalesOrderJournal : Migration
{
    public override void Up() => Create.JournalTable("sales.order", role: "sales_silo");

    public override void Down() => Delete.JournalTable("sales.order");
}
```

`Create.JournalTable("sales.order")` creates `journals.sales_order`, its catalog row, and its snapshot table
`snapshots.sales_order`, and `Delete.JournalTable("sales.order")` deletes all three. Run the application's runner
(`.WithMigrationsIn(typeof(M20270115093000CreateSalesOrderJournal).Assembly)`) after Cairn's. To relay the aggregate
type to a broker, add `Create.RelaySource` and `Create.RelayAccess` to the same migration (see
[Running the relay](#running-the-relay)).

### 2. Write the events

Every event implements `IJournalEvent`. The current ones derive from the aggregate's event base type; an older major,
which is only read and upcast, never raised, stands on its own. Each is serialized with a source-generated
`JsonTypeInfo` (see [JSON for stored events](#json-for-stored-events)), and the current ones are Orleans-serializable
too, since the grain's log holds them.

```csharp
[GenerateSerializer, Alias("sales.order-event")]
public abstract record OrderEvent : IJournalEvent;

[GenerateSerializer, Alias("sales.order-placed")]
public sealed record OrderPlaced(
    [property: Id(0), JsonPropertyName("amount")] decimal Amount,
    [property: Id(1), JsonPropertyName("currency")] string Currency) : OrderEvent;

public sealed record OrderPlacedV1([property: JsonPropertyName("amount")] decimal Amount) : IJournalEvent;

[JsonSourceGenerationOptions(
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    UseStringEnumConverter = true,
    RespectRequiredConstructorParameters = true,
    RespectNullableAnnotations = true)]
[JsonSerializable(typeof(OrderPlaced))]
[JsonSerializable(typeof(OrderPlacedV1))]
public sealed partial class OrderJson : JsonSerializerContext;
```

### 3. Write the state and the grain

```csharp
public sealed class OrderState
{
    public bool Placed { get; set; }

    public DateTimeOffset? PlacedAt { get; set; }

    public decimal Amount { get; set; }

    public string? Currency { get; set; }

    public void Apply(IJournalEnvelope<OrderPlaced> placed)
    {
        Placed = true;
        PlacedAt = placed.OccurredAt;
        Amount = placed.Data.Amount;
        Currency = placed.Data.Currency;
    }
}

[Aggregate("sales.order")]
[LogConsistencyProvider(ProviderName = "Journal")]
public sealed partial class OrderGrain : JournaledAggregate<OrderState, OrderEvent>, IOrderGrain
{
    public Task Place(decimal amount, string currency) =>
        Execute(state => state.Placed
            ? throw new InvalidOperationException("The order is placed already.")
            : [new OrderPlaced(amount, currency)]);
}
```

- `[Aggregate("sales.order")]` names the stored aggregate type, so renaming the class changes nothing stored.
- `Execute` runs a command: the decision gets the current state, and returns the events to raise or throws to reject
  the command (see [Commands raise conditionally](#commands-raise-conditionally)).
- The state folds the events, with a public `Apply` for each: one that takes the event, or its
  `IJournalEnvelope<TEvent>` to use its metadata, such as when it occurred. An `Apply` is pure, and never throws for an
  event that was raised.
- The grain is `partial`, and the Cairn source generator writes its `Apply`, which calls the state's `Apply` for each
  event. An event with no `Apply` fails the build (see [Folding events into the state](#folding-events-into-the-state)).

### 4. Register it on the silo

```csharp
silo.AddCustomStorageBasedLogConsistencyProvider("Journal");
silo.AddEventJournal(options => options.Source = "/sales/order-service");
silo.Services.AddSingleton(NpgsqlDataSource.Create(siloConnectionString));
silo.Services.AddCairnPostgreSqlJournal();
silo.Services.AddJournalAggregate<OrderGrain>(aggregate => aggregate
    .WithEvent(OrderJson.Default.OrderPlaced,
               type: "com.example.sales.order.placed.v2",
               dataschema: "https://example.com/schemas/sales/order/placed/v2.1.json")
    .WithUpcaster<OrderPlacedV1, OrderPlaced>(OrderJson.Default.OrderPlacedV1, v1 => new OrderPlaced(v1.Amount, "EUR")));
```

The connection string is the silo's role's (`sales_silo` above), not the migration role's. Cairn's options never
hold a connection string: register the `NpgsqlDataSource` yourself, from your own configuration.

### 5. Call it

A grain key is `<organization>/<aggregate-id>`. Every command needs an actor, which the caller sets in the Orleans
`RequestContext` before calling:

```csharp
JournalRequestContext.SetActor(authType: "app_user", authId: "user-0001");
await grains.GetGrain<IOrderGrain>("org-01/order-0001").Place(120.00m, "CHF");
```

The event is stored in `journals.sales_order` with the type `com.example.sales.order.placed.v2`, the organization
`org-01`, the aggregate id `order-0001`, and version 1.

## Configuration

### `EventJournalOptions`

Set with `silo.AddEventJournal(options => ...)`, and validated when the silo starts.

| Option | Default | What it is |
| --- | --- | --- |
| `Source` | none, required | The CloudEvent `source` of every event the silo's aggregates raise, such as `/sales/order-service` or `urn:example:sales`. A URI-reference with no white space. |
| `MaxExecuteAttempts` | `3` | The most times a command runs: once, and again after each conflict it loses. From 1. |
| `PrivilegeCheck` | `Warn` | What the silo does when its journal role has more rights than it needs: `Off`, `Warn`, or `Fail`. |
| `StartupRetryTimeout` | 1 minute | How long the silo keeps trying to reach an unavailable journal when it starts. Zero tries once. |
| `SnapshotQueueCapacity` | `1024` | How many background snapshot writes the silo's queue holds. When it's full, a write is dropped and logged. From 1. See [Snapshots](#snapshots). |
| `SnapshotWriters` | `2` | How many writers drain that queue, one write at a time each. From 1. |
| `SnapshotDrainTimeout` | 5 seconds | How long the silo waits for the queued snapshot writes when it stops; what's left is dropped. Zero or more. |

`AddEventJournal` also registers `TimeProvider.System` and the UUIDv7 `IJournalEventIdGenerator`, unless you
registered your own, the startup checks, the health check, and the telemetry.

### `PostgreSqlJournalOptions` and `PostgreSqlJournalEraserOptions`

Set with `AddCairnPostgreSqlJournal(options => ...)` and `AddCairnPostgreSqlJournalEraser(options => ...)`.

| Option | Default | What it is |
| --- | --- | --- |
| `DataSourceKey` | `null` | The service key of a keyed `NpgsqlDataSource`, or `null` for the unkeyed one. Not empty or white space. |

```csharp
silo.Services.AddKeyedSingleton("journal", NpgsqlDataSource.Create(siloConnectionString));
silo.Services.AddCairnPostgreSqlJournal(options => options.DataSourceKey = "journal");
```

### `JournalMigrationOptions`

Set with `runner.AddCairnJournal(options => ...)`.

| Option | Default | What it is |
| --- | --- | --- |
| `VersionTableSchemaName` | `public` | The schema of Cairn's version table. It must exist already, and can't be `journals`, `snapshots`, or `relays`. |
| `VersionTableName` | `cairn_version_info` | The name of Cairn's version table, apart from the application's. At most 51 bytes. |

Both names match `^[a-z][a-z0-9_]*$`. Cairn's runner can't use FluentMigrator's `TransactionPerSession`, which would
run every one of Cairn's migrations in one transaction: resolving the runner fails with it.

### `JournalRelayOptions`

One per relay, named by the relay. Set with `relay.Configure(options => ...)` in `AddCairnRelay`, and validated when
the relay starts.

| Option | Default | What it is |
| --- | --- | --- |
| `RequiredOrdering` | `null`, any | The weakest ordering the relay accepts from its strategy: `PerStream`, `PerPartition`, or `CommitOrder`. A strategy that declares less stops the relay when it starts. `relay.RequireOrdering(...)` sets it. |
| `PublishRetryInitialDelay` | 1 second | How long the relay waits before it publishes a batch again, after the first failure. Each failure doubles it. More than zero. |
| `PublishRetryMaxDelay` | 1 minute | The longest the relay waits between two tries of a batch. At least `PublishRetryInitialDelay`. |
| `ClaimInterval` | 10 seconds | How often the relay lists its strategy's partitions, and tries to claim those it doesn't hold: new aggregate types, ones another instance let go, and its own lost claims. More than zero. |
| `ValidationRetryInterval` | 30 seconds | How long the relay waits before it runs its strategy's startup checks again, after they found an error. More than zero. |
| `LagThreshold` | 5 minutes | How far behind a partition may be before the relay's health check is degraded. `null` doesn't report the lag. |

### `TransactionHorizonOptions`

One per relay. Set with `postgres.UseTransactionHorizon(options => ...)`.

| Option | Default | What it is |
| --- | --- | --- |
| `AggregateTypes` | empty: every one opted in | The aggregate types the relay reads, such as `["sales.order"]`. Empty reads every catalogued aggregate type opted in with `Create.RelaySource`, and one opted in later from its first event. List them for a role granted only some (`Create.RelayAccess(role, aggregateTypes)`). |
| `BatchSize` | `100` | The most events one batch holds. From 1 to 10,000. |
| `PollMinDelay` | 100 milliseconds | How long a claim waits after a read that found nothing. Each empty read doubles it, and a read that finds events resets it. More than zero. |
| `PollMaxDelay` | 5 seconds | The longest a claim waits between two reads. At least `PollMinDelay`. |
| `LockCheckInterval` | 10 seconds | How often a claim checks that its connection still holds its lock, so a lost claim stops publishing within that time, even while a publish is retried. More than zero. |
| `PrivilegeCheck` | `Warn` | What the startup checks do when the relay's role has more rights than it needs: `Off`, `Warn`, or `Fail`. |

### `OrleansStreamPublisherOptions`

Set with `services.Configure<OrleansStreamPublisherOptions>(options => ...)`, for `OrleansStreamJournalEventPublisher`.

| Option | Default | What it is |
| --- | --- | --- |
| `StreamProviderName` | none, required | The name of the Orleans stream provider to publish to, registered in the relay's host. |
| `StreamIdMapper` | `DefaultStreamId` | The stream an event is published on. The default is `StreamId.Create(aggregateType, "<organization>/<aggregate id>")`: one stream per aggregate. |

### Request context

A journal aggregate reads these keys from the Orleans `RequestContext` when it raises events. Set them on the
caller's side; Orleans carries them with the call. The constants are in `JournalRequestContext`.

| Key | Stored as | Required |
| --- | --- | --- |
| `cairn.authtype` | `authtype`: the kind of actor, such as `app_user` or `service_account`. No white space. | Yes |
| `cairn.authid` | `authid`: the actor's id. Not blank. | Yes |
| `cairn.source` | `source`: the CloudEvent source of the call's events, in place of `EventJournalOptions.Source`. A URI-reference with no white space. | No |
| `cairn.correlationid` | `correlationid`: a `Guid`, or a string that holds one. | No |
| `cairn.causationid` | `causationid`: a `Guid`, or a string that holds one. | No |
| `traceparent`, `tracestate` | `traceparent`, `tracestate`, as Orleans' activity propagation (`AddActivityPropagation`) sets them. | No |

`JournalRequestContext.SetActor(authType, authId)` sets the first two, and checks them. A command called without an
actor is rejected, so no stored event has an invented one. `JournalRequestContext.SetSource(source)` sets the source,
such as `/sales/import` for the events of an import; a source that's set but can't be stored fails the command. A
trace context that can't be stored is dropped, and the command still runs.

## Database roles

Use a role for each, never one:

| Role | Rights | Granted by |
| --- | --- | --- |
| The migration role | Creates the `journals` and `snapshots` schemas, their tables, and the grants. | You. |
| The silo's role | `SELECT` and `INSERT` on its journal tables; `SELECT`, `INSERT`, and `UPDATE` on its snapshot tables; `USAGE` on the `journals` and `snapshots` schemas and the `journals.position` sequence; `SELECT` on `journals.aggregates` and `journals.schema_version`. | `Create.JournalTable(type, role: "...")`, and Cairn's migration that creates `snapshots`, for the roles of journal tables created before it. |
| The eraser's role | `DELETE` and `SELECT` on every journal table and every snapshot table it erases from (all of them, unless you erase by aggregate type), `SELECT` on `journals.aggregates`, and `USAGE` on the `journals` and `snapshots` schemas. Only if you erase organizations. | You. |
| The relay's role | `SELECT` on the journal tables it relays, `journals.aggregates`, and `journals.schema_version`; `SELECT`, `INSERT`, and `UPDATE` on `relays.checkpoints`; `USAGE` on the `journals` and `relays` schemas. Only if you run a relay. | `Create.RelayAccess(role)`, or `Create.RelayAccess(role, aggregateTypes)`, in your migrations. |

The silo's role can't update or delete events, so the silo can't rewrite the journal. It may replace a snapshot, a
cache of an aggregate's state, but never delete one. Don't run the silo as the
migration role: the startup checks report the excess rights (see `PrivilegeCheck`). The relay's role can't change or
delete an event, or write anything but its checkpoints.

The relay's role may also be a member of `pg_read_all_stats`, if you choose
([ADR 0008](docs/decisions/0008-name-a-health-check-per-relay-and-read-open-transactions-optionally.md)). Then the relay
reports how old the transaction holding it back is, whoever's it is (see
[The relay's telemetry](#the-relays-telemetry)). Without it, PostgreSQL shows the relay only its own sessions. The right is read-only, but server-wide: it shows every
session's query text, which may hold data. `Create.RelayAccess` never grants it, and the startup checks don't report
it.

## Startup checks and health

When the silo starts, before it becomes active, Cairn checks the registrations of every journal aggregate: every
event type registered, no event from outside its base type's assembly for a grain with a generated `Apply`, a path
from every older major to the current one, no `type` mapped to two CLR types, no aggregate type used by two grains,
and, for a grain that takes snapshots, a `JsonTypeInfo` passed to `WithSnapshots` for the grain's own `TState`. A
problem stops the silo.

Then, for each grain under `CustomStorage`, it checks the journal through the store's `IJournalValidator`, such as the
one `AddCairnPostgreSqlJournal()` registers. It only reads.

- **Something missing stops the silo**: a journal table, its catalog row, a column, the `SELECT` or `INSERT` right,
  or a schema older than the build needs. The error names the aggregate type and what's missing. Run Cairn's
  migrations before you deploy a silo that needs them.
- **Excess rights** of the store's role, such as `UPDATE`, `DELETE`, `TRUNCATE`, owning a table, or being a superuser,
  follow `EventJournalOptions.PrivilegeCheck`: `Warn` (the default) logs a warning, `Fail` stops the silo, `Off`
  ignores them.
- **An aggregate type in the journal that the silo doesn't register** is a warning.
- **An unavailable journal**, such as a database that's still starting, is tried again after 1 second, then 2, 4,
  and so on up to 30, within `EventJournalOptions.StartupRetryTimeout`. Other errors, such as a failed login, stop
  the silo at once.

For each grain under `CustomStorage` that takes [snapshots](#snapshots), it also checks the snapshot store through
its `IJournalSnapshotValidator`, the same way: the snapshot table `snapshots.<table>` must exist, the role must have
`SELECT`, `INSERT`, and `UPDATE` on it and be able to read every column, or the silo stops. `DELETE`, `TRUNCATE`, or
owning the table are excess rights, and follow `PrivilegeCheck`.

Under `CustomStorage`, a journal store and its `IJournalValidator` must be registered, or the silo stops. A store
comes with its validators: one with nothing to check registers a validator that returns no findings. A grain that
takes snapshots needs an `IJournalSnapshotStore` and an `IJournalSnapshotValidator` too, such as the ones
`AddCairnPostgreSqlJournal()` registers, or the silo stops: it never runs without its snapshots.

So a silo never mixes stores, `AddCairnPostgreSqlJournal()` throws if another `IJournalStore`,
`IJournalSnapshotStore`, `IJournalValidator`, or `IJournalSnapshotValidator` is already registered. Register your own
store and its validators without it.

The outcome is the health check `cairn-journal`, tagged `startup` and `ready`: unhealthy until the checks have
passed, degraded when they passed with warnings, and healthy otherwise. It reports what the silo found when it
started, and doesn't query the journal on each probe. Map it to your probes as your host does, such as:

```csharp
app.MapHealthChecks("/healthz/ready", new() { Predicate = check => check.Tags.Contains("ready") });
```

### The relay's startup checks and health

When a relay starts, its strategy checks what the relay needs, connected as the relay is. The transaction horizon
checks:

- the schema version, `USAGE` on the `journals` and `relays` schemas, and `SELECT` on `journals.aggregates`;
- each journal table it relays (every catalogued one opted in with `Create.RelaySource`, or those in
  `TransactionHorizonOptions.AggregateTypes`): that it exists, the `SELECT` right, and every column it reads. A table
  created after `Create.RelayAccess` ran isn't granted: run `Create.RelayAccess` again, in the migration that creates
  it. A listed aggregate type whose table isn't opted in is an error that names `Create.RelaySource`; with no type
  listed, such a table isn't relayed, and isn't checked;
- `relays.checkpoints`: that it exists, the `SELECT`, `INSERT`, and `UPDATE` rights, and its columns.

**An error stops the relay from publishing**, not just one partition: it publishes nothing, logs each finding, and
checks again after `JournalRelayOptions.ValidationRetryInterval`, until none is found. So do checks that can't run,
such as with the database down. Each finding names the aggregate type and what's missing.

- **A missing or invalid `<table>_relay_idx`**, or one on other columns, is a warning: the relay reads the whole table
  for every batch without it. Run `Create.RelaySource` again, in a migration, which builds it.
- **Excess rights** follow `TransactionHorizonOptions.PrivilegeCheck`: `Warn` (the default) is a warning, `Fail` an
  error, `Off` ignores them. They're anything beyond `SELECT` on the journal tables and the catalog, `DELETE` or
  `TRUNCATE` on `relays.checkpoints`, owning one of them, or a superuser, which is reported once.

Each relay has a health check of its own, `cairn-relay:<relay name>`, tagged `startup` and `ready`:

- **unhealthy** until its startup checks pass, listing what they found, and once the relay has stopped;
- **degraded** when they passed with warnings, or when a partition the instance holds is further behind than
  `JournalRelayOptions.LagThreshold` (5 minutes by default; `null` turns it off). A publish that keeps failing shows
  as a lag that grows;
- **healthy** otherwise.

The lag is how long a partition has been behind, and it's reported on every probe until the partition catches up
([ADR 0010](docs/decisions/0010-report-a-relays-lag-until-it-catches-up.md)):

- while a batch is read and not yet acknowledged, it's the time since the batch's oldest event was recorded;
- between two batches, while the strategy said more follows (`RelayBatch.HasMore`), it's the time since the newest
  event acknowledged was recorded;
- once a batch that reaches the end is acknowledged, the partition is caught up. The transaction horizon knows when
  that is: it reads one row more than `TransactionHorizonOptions.BatchSize`. A strategy of your own that can't tell
  reports the lag only while a batch is in flight.

It doesn't query the journal on each probe. An event held behind the transaction horizon isn't read yet, so it isn't
in this lag: `cairn.relay.horizon.held_event.age` reports it. `AddCairnRelay` only registers the check: add the health
check service with `services.AddHealthChecks()`, as your host does to report any check.

## Telemetry

Cairn reports what the journal does through `System.Diagnostics`, and references no OpenTelemetry package. Collect it
by name, with the constants in `CairnTelemetry`:

```csharp
services.AddOpenTelemetry()
    .WithTracing(tracing => tracing.AddSource(CairnTelemetry.ActivitySourceName))
    .WithMetrics(metrics => metrics.AddMeter(CairnTelemetry.MeterName));
```

Both names are `Escendit.Orleans.EventSourcing.Cairn`. The meter is created through the silo's `IMeterFactory`.

On PostgreSQL, Npgsql traces its own queries. Add them with `AddNpgsql()` from the `Npgsql.OpenTelemetry` package, at
the same version as Npgsql, and each query is a span under the `cairn.journal.append`, `cairn.journal.read`,
`cairn.snapshot.read`, or `cairn.snapshot.write` it ran for:

```csharp
services.AddOpenTelemetry()
    .WithTracing(tracing => tracing.AddSource(CairnTelemetry.ActivitySourceName).AddNpgsql());
```

| Span | Attributes |
| --- | --- |
| `cairn.journal.append`: an append to the store | `cairn.aggregate.type`, `cairn.event.count`, `cairn.append.outcome` |
| `cairn.journal.read`: a read of an aggregate's state, upcasting and folding included | `cairn.aggregate.type`, `cairn.read.reason`, `cairn.read.source`, `cairn.event.count` |
| `cairn.snapshot.read`: a read of an aggregate's snapshot, under its `cairn.journal.read` | `cairn.aggregate.type`, `cairn.snapshot.read.outcome` |
| `cairn.snapshot.write`: a write of an aggregate's snapshot to the store | `cairn.aggregate.type`, `cairn.snapshot.reason`, `cairn.snapshot.write.outcome` |

| Metric | Type | Unit | Attributes |
| --- | --- | --- | --- |
| `cairn.journal.appends` | counter | `{append}` | `cairn.aggregate.type`, `cairn.append.outcome` |
| `cairn.journal.conflicts` | counter | `{conflict}` | `cairn.aggregate.type` |
| `cairn.journal.read.events`: the replay length | histogram | `{event}` | `cairn.aggregate.type`, `cairn.read.reason`, `cairn.read.source` |
| `cairn.journal.append.duration` | histogram | `s` | `cairn.aggregate.type`, `cairn.append.outcome` or `error.type` |
| `cairn.journal.read.duration` | histogram | `s` | `cairn.aggregate.type`, `cairn.read.reason`, and `cairn.read.source`, or `error.type` on failure |
| `cairn.snapshot.reads` | counter | `{read}` | `cairn.aggregate.type`, `cairn.snapshot.read.outcome`, and `error.type` |
| `cairn.snapshot.read.duration`: deserialization included | histogram | `s` | `cairn.aggregate.type`, `cairn.snapshot.read.outcome`, and `error.type` |
| `cairn.snapshot.writes` | counter | `{write}` | `cairn.aggregate.type`, `cairn.snapshot.reason`, `cairn.snapshot.write.outcome`, and `error.type` |
| `cairn.snapshot.write.duration`: the writes the store answered or failed | histogram | `s` | `cairn.aggregate.type`, `cairn.snapshot.reason`, and `error.type` on failure |
| `cairn.snapshot.queue.length`: the background writes queued, and not yet taken by a writer | up-down counter, observed | `{write}` | none: one per silo |

- **`cairn.append.outcome`** is `appended`, or `conflict` when another writer appended first. An append the store
  fails isn't counted in `cairn.journal.appends`; its span has the error status, and its duration the `error.type`.
- **`cairn.read.reason`** is `activation` for the reads until the activation's state is first loaded, and `reload`
  for every read after that, such as after a lost conflict. Filter on `activation` for the replay length per
  activation.
- **`cairn.read.source`** is `snapshot` when the read started from the aggregate's [snapshot](#snapshots), and
  `journal` when it read from the stream's first event. With `snapshot`, `cairn.event.count` and
  `cairn.journal.read.events` are the number of events read after the snapshot.
- **`cairn.snapshot.read.outcome`** is `used`, or why the snapshot was ignored: `missing`, `state_mismatch` (another
  state version or state hash), `event_mismatch` (its event isn't stored), `unreadable` (its data isn't a state, with
  the deserializer's `error.type`), `failed` (the store failed, with its `error.type`; the span has the error
  status), or `cancelled` (the read was cancelled first, with its `error.type`; the span has the error status, and
  nothing is logged). Only `failed` and `cancelled` are errors: the journal answers the read in every case but `used`
  and `cancelled`, and a cancelled read fails.
- **`cairn.snapshot.reason`** is `command` (after a command, awaited), `request` (`TakeSnapshot()`, awaited), or
  `read` (after a replay, in the background). A background write is a span of its own, linked to the
  `cairn.journal.read` that queued it.
- **`cairn.snapshot.write.outcome`** is `written` when the store answered (it wrote the snapshot, had it or a later
  one already, or has no event at its version), `failed` when the store or the state's serialization failed (with
  `error.type`; a state that can't be serialized has no span and no duration), or `dropped` when a background write
  was dropped: the queue was full, or the silo stopped first.
- **`error.type`** is the full name of the exception's type. A failed span has no status description, and no
  exception event.
- **An event that can't be stored**, such as one of an unregistered type, fails the command before it reaches the
  store, and isn't reported here.

The logs, under the category `Escendit.Orleans.EventSourcing.Cairn.Diagnostics.JournalTelemetry`, are a read and an
append at `Debug` (event ids 101 and 102), an append that lost a conflict at `Information` (103), and a command that
lost a conflict on each of its attempts at `Warning` (104). For snapshots: a snapshot that couldn't be read (105), or
isn't a state of the build (106), at `Warning`; one of another state, or at an event that isn't stored, at `Debug`
(107); a snapshot write that failed (108), a background write dropped because the queue was full or stopped (109),
and the number of background writes dropped when the silo stopped (110), at `Warning`.

Spans, metrics, and logs carry the aggregate type, and never the organization, the aggregate id, an event's data, or
an exception's message. Under `LogStorage`, the journal isn't used, so nothing is reported.

### The relay's telemetry

The relay reports through the same `ActivitySource` and `Meter` names, which `CairnRelayTelemetry` holds too, since
the relay doesn't reference the core package. A host that collects the journal's gets the relay's. The meter is
created through the host's `IMeterFactory`. Everything carries `cairn.relay.name` and `cairn.aggregate.type`, and
never the organization, the aggregate id, an event's data, or an exception's message.

| Span | Attributes |
| --- | --- |
| `cairn.relay.publish`: one attempt to publish a batch, a producer span | `cairn.relay.name`, `cairn.aggregate.type`, `cairn.event.count`, `cairn.relay.publish.outcome`, and `error.type` on failure |

| Metric | Type | Unit | Attributes |
| --- | --- | --- | --- |
| `cairn.relay.publishes`: each attempt | counter | `{publish}` | `cairn.relay.name`, `cairn.aggregate.type`, `cairn.relay.publish.outcome`, and `error.type` on failure |
| `cairn.relay.publish.duration` | histogram | `s` | as `cairn.relay.publishes` |
| `cairn.relay.retries`: each try after a failed one | counter | `{retry}` | `cairn.relay.name`, `cairn.aggregate.type` |
| `cairn.relay.batch.events`: the events in each published batch | histogram | `{event}` | `cairn.relay.name`, `cairn.aggregate.type` |
| `cairn.relay.events`: the events published | counter | `{event}` | `cairn.relay.name`, `cairn.aggregate.type` |
| `cairn.relay.lag`: from each event's `recorded_at` to its publish | histogram | `s` | `cairn.relay.name`, `cairn.aggregate.type` |
| `cairn.relay.horizon.held_event.age`: how long the oldest committed event the horizon holds back has waited; 0 when none | gauge, observed | `s` | `cairn.relay.name`, `cairn.aggregate.type` |
| `cairn.relay.horizon.transaction.age`: how old the oldest transaction that holds an id is, anywhere on the server | gauge, observed | `s` | `cairn.relay.name`, `cairn.aggregate.type` |

- **`cairn.relay.publish.outcome`** is `published`, or `failed` when the publisher threw. A failed attempt's span has
  the error status, with the exception's type as its description.
- **The horizon's gauges** are measured by the instance that holds the partition, after a read, at most once per
  `TransactionHorizonOptions.PollMaxDelay`, whether or not it has caught up, so they stay current while it works
  through a backlog. They aren't measured while no read runs, such as while a publish is retried. A held event's age
  that grows means a transaction is holding the horizon back. **`cairn.relay.horizon.transaction.age`** is reported
  only for the transactions the relay's role can see: its own, or every one with
  [`pg_read_all_stats`](#database-roles).

The relay's logs are under the category `Escendit.Orleans.EventSourcing.Cairn.Relay.Hosting.JournalRelayService`.

## For grain authors

### Commands raise conditionally

Two activations of one aggregate can run at once for a short time, such as after a silo fails. Each decides on the
state it loaded, and both append at the same version: one wins, and the other loses a conflict. What happens to the
loser depends on how it raised its events.

Take an account at version 5, with a balance of 100 and the rule that the balance never goes below 0. Two activations
both loaded version 5. A withdraws 80, and B withdraws 50.

| | Plain `RaiseEvent` | `RaiseConditionalEvents` |
| --- | --- | --- |
| A appends at version 5 | Succeeds: version 6, balance 20. | Succeeds: version 6, balance 20. |
| B appends at version 5 | Conflict. | Conflict. |
| What Orleans does | Reloads, and resubmits B's same event without running B's command again: version 7, balance **−30**. | Returns `false`, and drops B's event. B reloads, runs the command again on balance 20, and rejects it. |

With `RaiseEvent`, a decision made on stale state gets stored anyway. So a command must raise conditionally, and on a
lost conflict reload and decide again. `WriteConflictTests` pins this behaviour of Orleans, so an Orleans update that
changes it fails Cairn's build.

You don't write that loop. `Execute` is Cairn's own `protected` method on `JournaledAggregate`, not an Orleans API.
Orleans' `JournaledGrain` gives you `RaiseEvent`, `RaiseEvents`, `RaiseConditionalEvent`, `RaiseConditionalEvents`,
`ConfirmEvents`, `RefreshNow`, and `TransitionState`; `Execute` uses them for you. On a `JournaledAggregate`, a call to
the first five fails the build (`CAIRN007`): they'd skip the metadata, the checks, and the conflict handling. Written by
hand on a plain `JournaledGrain`, a command looks like this:

```csharp
public async Task Withdraw(decimal amount)
{
    for (var attempt = 1; attempt <= 3; attempt++)
    {
        if (State.Balance < amount)
        {
            throw new InsufficientFundsException();
        }

        if (await RaiseConditionalEvent(new Withdrawn(amount)))
        {
            return;
        }

        await RefreshNow();
    }

    throw new InvalidOperationException("The withdrawal lost every conflict.");
}
```

On `JournaledAggregate`, the same command is:

```csharp
public Task Withdraw(decimal amount) =>
    Execute(state => state.Balance < amount
        ? throw new InsufficientFundsException()
        : [new Withdrawn(amount)]);
```

`Execute(Func<TState, TEvent[]> decide)`:

1. runs `decide` on the current `State`: it returns the events to raise (none is fine, and stores nothing), or
   throws to reject the command;
2. creates each event's metadata: its id, its times, the source, the actor, the correlation and causation ids, and
   the trace context;
3. raises them with `RaiseConditionalEvents`;
4. when that returns `false`, calls `RefreshNow()` and goes back to step 1, on the reloaded state;
5. after `EventJournalOptions.MaxExecuteAttempts` attempts (3 by default), throws `AggregateConflictException`.
   Nothing of the command was stored, and the caller can send it again.

So the decision runs more than once. Keep it pure: read only the state and the command's arguments, and never read a
clock, create an id, or call a service or another grain inside it. Do that before `Execute`, and pass the result in.

### Folding events into the state

The state folds the events. For each event, give it a public `Apply` that returns `void` and takes one of:

- the event, such as `Apply(OrderLineAdded added)`;
- its envelope, such as `Apply(IJournalEnvelope<OrderPlaced> placed)`, to use its metadata (see
  [Using an event's metadata](#using-an-events-metadata));
- either of them for a type the event derives from or an interface it implements, such as
  `Apply(IJournalEnvelope<OrderLineEvent> line)`, which folds every line event that has no `Apply` of its own.

Declare the grain `partial`, and the Cairn source generator, which comes with the package, writes its `Apply`. Exactly
one of the state's methods runs for each event, the most specific: the one for the event's own type, else for its
nearest base class, else for its most specific interface; for one type, the one that takes the envelope. The events
are the concrete types that derive from the grain's event base type in that type's assembly, the ones the
[startup checks](#startup-checks-and-health) require to be registered. An event declared in another assembly gets no
case, so the startup checks stop a silo that registers one for a grain with a generated `Apply`: declare it next to
its base type, or write the grain's `Apply` yourself. Every other problem shows in the build:

| Diagnostic | Severity | When |
| --- | --- | --- |
| `CAIRN001` | Error | An event has no `Apply` on the state. |
| `CAIRN002` | Error | Two `Apply` methods fit an event equally well, such as two for unrelated interfaces of it. |
| `CAIRN003` | Error | A public `Apply` on the state returns a value, or doesn't take one event or one envelope. |
| `CAIRN004` | Error | The grain, or a type it's nested in, isn't `partial`, and the grain doesn't override `Apply`. |
| `CAIRN005` | Error | The generator can't write the grain's `Apply`: the grain is generic, its event type is `IJournalEvent` itself, or it can't name one of its events. |
| `CAIRN006` | Warning | An `Apply` on the state fits no event, or every event it fits has a more specific one. |
| `CAIRN007` | Error | A journal aggregate raises with Orleans' own methods instead of `Execute`. |

A grain can override `protected void Apply(TState state, IJournalEnvelope<TEvent> envelope)` itself instead, and
dispatch each event on its own, such as with a `switch` on `envelope.Data`. The generator leaves it alone, and nothing
checks that it folds every event.

### Using an event's metadata

An `Apply` that takes the envelope gets the event in `Data`, and the metadata created when it was raised: `Id`,
`Organization`, `Source`, `OccurredAt`, `RaisedAt`, `AuthType`, `AuthId`, `CorrelationId`, `CausationId`,
`TraceParent`, and `TraceState`. It's the same when the event is raised and when it's read back, so the state folds
the same either way. The aggregate's version and the time the journal recorded the event aren't in it, for that
reason. Upcasters change the event, never its metadata.

- Use `OccurredAt` for when something happened, and the actor (`AuthType`, `AuthId`) only where the domain needs who
  did it. Leave the trace context out of the state: it's different for every call, and only makes the state and its
  snapshots bigger.
- Metadata in the state is kept wherever the state is kept: in its snapshots, in `LogStorage`'s grain storage, and in
  what the grain returns. The actor is personal data. [Erasing an organization](#erasing-an-organization) deletes its
  snapshots with its events; under `LogStorage`, erase the grain storage yourself.
- An aggregate type that takes snapshots and starts using the metadata raises its `stateVersion`, or its older
  snapshots restore a state without it (see [Snapshots](#snapshots)).
- To test a state, build the envelope:

  ```csharp
  var placed = new JournalEnvelope<OrderPlaced>
  {
      Data = new OrderPlaced(120.50m, "EUR"),
      Id = Guid.Parse("01940000-0000-7000-8000-000000000001"),
      Organization = "org-01",
      OccurredAt = at,
      RaisedAt = at,
      AuthType = "app_user",
      AuthId = "user-01",
  };
  state.Apply(placed);
  ```

  Grain code never builds one: `Execute` creates them.

### One grain, two providers

A grain on `JournaledAggregate` names a log-consistency provider (`"Journal"` here), and the silo decides what's
registered under that name. The grain code is the same under both:

```csharp
// Cairn's journal on PostgreSQL.
silo.AddCustomStorageBasedLogConsistencyProvider("Journal");
silo.Services.AddSingleton(NpgsqlDataSource.Create(siloConnectionString));
silo.Services.AddCairnPostgreSqlJournal();

// Or Orleans' own log, in grain storage: no database, such as for local development and tests.
silo.AddLogStorageBasedLogConsistencyProvider("Journal");
silo.AddMemoryGrainStorageAsDefault();

// Both need these, as in the quick start.
silo.AddEventJournal(options => options.Source = "/sales/order-service");
silo.Services.AddJournalAggregate<OrderGrain>(aggregate => aggregate
    .WithEvent(OrderJson.Default.OrderPlaced, "com.example.sales.order.placed.v2", "https://example.com/schemas/sales/order/placed/v2.1.json")
    .WithUpcaster<OrderPlacedV1, OrderPlaced>(OrderJson.Default.OrderPlacedV1, v1 => new OrderPlaced(v1.Amount, "EUR")));
```

Never make a grain depend on which one is registered. Cairn's own tests run the same commands under both, and
compare the results step for step.

### What differs under `LogStorage`

Under `LogStorage`, Orleans keeps the whole log in grain storage, and never calls Cairn's journal. So:

- **Upcasters don't run.** The log holds the events as they were raised, in their envelopes and their CLR shape, read
  back by the grain storage's serializer. After an event's shape changes, reset the local data (such as a development
  database's grain storage) instead of expecting old events to upcast.
- **The database checks at startup are skipped.** The registration checks still run.
- **A long log gets slow.** Grain storage reads and writes the whole log as one value, so each append costs more as
  the log grows.
- **The events must be readable by the grain storage's serializer**, which is JSON by default.
- **Nothing is reported** through Cairn's telemetry.
- **Snapshots don't apply.** `WithSnapshots` is accepted and ignored, and `TakeSnapshot()` does nothing, so the
  grain's code and registration don't change between providers.

### Snapshots

Every activation reads its aggregate's events. For a long stream, turn snapshots on: the activation then reads the
latest snapshot of the state, and only the events after it. A snapshot is a cache, never the source of truth:
deleting every snapshot only makes activations slower.

```csharp
silo.Services.AddJournalAggregate<OrderGrain>(aggregate => aggregate
    .WithEvent(OrderJson.Default.OrderPlaced, "com.example.sales.order.placed.v2", "https://example.com/schemas/sales/order/placed/v2.1.json")
    .WithSnapshots(OrderJson.Default.OrderState, stateVersion: 1));
```

- **When one is taken.** When the activation is at least `every` events past its last snapshot (1,000 by default;
  `.WithSnapshots(..., every: 500)` sets another): after a command, before the call returns, and after a read that
  replayed that many, in the background, so the read doesn't wait. A grain can also take one on request, such as after
  a command that closes the aggregate, with `await TakeSnapshot();`. A snapshot is of the confirmed state, and a
  failed write is logged, never the command's failure.
- **When one is ignored.** A snapshot is read only if it was written with the same `stateVersion`, the same JSON
  contract of the state, and at an event that's still stored. Otherwise, or if its data can't be read, or the read
  fails, the stream is read from its first event, and the activation writes a new snapshot in the background.
  Snapshots are never upcast.
- **`TState` must round-trip through its JSON**: applying the same events to a state, and to its deserialized copy,
  gives the same state. Write it with `[JsonPropertyName]` on every property, as for events, and test it:

  ```csharp
  var state = new OrderState();
  foreach (var @event in events) state.Apply(@event);
  var copy = JsonSerializer.Deserialize(JsonSerializer.SerializeToUtf8Bytes(state, OrderJson.Default.OrderState), OrderJson.Default.OrderState)!;
  copy.Apply(next);
  state.Apply(next);
  Assert.Equivalent(state, copy);
  ```

- **Raise `stateVersion`** when what `Apply` makes of an event changes, such as after a bug fix, or when a custom
  `JsonConverter` in the state writes different JSON. A change to the state's JSON shape (a property renamed, added,
  removed, or retyped) is noticed without it, from a hash of the state's JSON contract. Forgetting to raise it gives a
  wrong state, silently, until the stream's next full replay.
- **After a release that changes `TState`**, every snapshot of the aggregate type is ignored at once: each stream's
  first activation replays all its events, as without snapshots, and queues a new snapshot. The queue is bounded
  (`SnapshotQueueCapacity`), so the database sees a steady trickle; a write it drops is queued again by the stream's
  next read. Expect slower activations until each stream has been read once.
- **Under `LogStorage`**, snapshots don't apply (see [What differs under `LogStorage`](#what-differs-under-logstorage)).

The silo's role needs `SELECT`, `INSERT`, and `UPDATE` on the snapshot tables, which `Create.JournalTable(type, role)`
grants (see [Database roles](#database-roles)), and the startup checks make sure of it.

### Moving from a plain `JournaledGrain`

A grain written on Orleans' `JournaledGrain<TState, TEvent>` moves to Cairn by changing its base class, and what
comes with it:

- [ ] Derive from `JournaledAggregate<TState, TEvent>` instead of `JournaledGrain<TState, TEvent>`. Its log entries
      become `IJournalEnvelope<TEvent>`s: the event and its metadata.
- [ ] Give the events a common base type that implements `IJournalEvent`, and a source-generated
      `JsonSerializerContext` (see [JSON for stored events](#json-for-stored-events)).
- [ ] Add `[Aggregate("<aggregate-type>")]` to the grain.
- [ ] Register the events, their CloudEvent `type` and `dataschema`, with `AddJournalAggregate<TGrain>`, and call
      `AddEventJournal` on the silo.
- [ ] Use grain keys of the form `<organization>/<aggregate-id>`. A key without an organization fails the activation.
- [ ] Replace `RaiseEvent`, `RaiseEvents`, `RaiseConditionalEvent(s)`, and `ConfirmEvents` in commands with
      `Execute`.
- [ ] Replace `TransitionState` with the state's public `Apply` methods, and declare the grain `partial` (see
      [Folding events into the state](#folding-events-into-the-state)). `TransitionState` is sealed on
      `JournaledAggregate`.
- [ ] Remove the grain's own `ICustomStorageInterface` implementation, if it had one.
- [ ] Set the actor on every caller with `JournalRequestContext.SetActor`.
- [ ] Create the journal table in a migration with `Create.JournalTable`, and register the store under
      `CustomStorage`.

**Existing data isn't carried over.** A log that `LogStorage` already stored holds `TEvent`s, not
`IJournalEnvelope<TEvent>`s, and a grain that implemented `ICustomStorageInterface` itself stored its events its own
way. Cairn has no import: a moved grain starts from an empty journal.

### Event versions and upcasters

An event's stored identity is its CloudEvent `type`, which ends in its major version:
`com.example.sales.order.placed.v2`.

- **A minor change**, such as a new optional property, keeps the `type`, and the `dataschema` moves on
  (`.../placed/v2.1.json`). Older minors deserialize into the current type, so give the new property a default, such
  as `string? Reference = null`.
- **A breaking change** is a new major: a new `type`, ending in `.v3`. Keep the old CLR type, rename it
  (`OrderPlacedV2`), register it for reading with `WithUpcaster`, and make the new one current with `WithEvent`.
- **An upcaster is one step**, from `v<N>` to `v<N+1>`. Cairn chains them up to the current major. Never write one
  that skips a version, and never change one that's released: a stored event must always upcast the same way.
- **An upcaster is pure**: the stored event in, the next major out. No I/O, no clock, no services, and no exceptions
  for a valid event.
- **A build can't read a newer major** than its own current one: the read fails, and the aggregate doesn't activate.
  During a rolling deployment, an older silo that activates an aggregate after a newer silo raised a new major fails
  to activate it. Plan the rollout of a new major with that in mind.

Stored events are never rewritten. Upcasting happens each time an event is read, and costs a few nanoseconds per step.

### JSON for stored events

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

The journal stores the bytes your `JsonTypeInfo` writes, exactly, in a `json` column, and gives them back the same.

### Aggregates

- **Keys** are `<organization>/<aggregate-id>`, such as `org-01/order-0001`. The organization holds no `/`; the
  aggregate id may. Every event is stored with the grain's organization, and every read filters by it.
- **Metadata** is created once, when an event is raised: its id (a UUIDv7, from `IJournalEventIdGenerator`), the time
  (from the silo's `TimeProvider`, in UTC, truncated to microseconds), and, from the `RequestContext`, the actor, the
  source, the correlation and causation ids, and the trace context. A retried append reuses it.
- **Reading** upcasts every stored event, puts it in its envelope with the metadata stored with it, and folds it with
  `Apply`. Orleans retries a failed read without end, so an
  event that can't be read (an unknown type, or an upcaster that throws) keeps the aggregate from activating; the
  startup checks catch most such causes before the silo starts. Events are checked before they're raised for the
  same reason: a command whose event can't be stored fails instead.
- **Clearing** isn't supported: `ClearStoredState` throws. Erase an organization's events with `IJournalEraser`.

## Running the relay

The relay reads the stored events of the journal, in order, and publishes them to a broker, at least once. It's in
development for version 2, in `Escendit.Orleans.EventSourcing.Cairn.Relay` and
`Escendit.Orleans.EventSourcing.Cairn.Relay.PostgreSQL` (the design is in
[ADR 0007](docs/decisions/0007-relay-the-journal-through-a-strategy.md)).

The relay is a `BackgroundService` on any generic host: a process of its own, or beside a silo. Each relay has a
name, its own progress, exactly one publisher, and one strategy, the transaction horizon on PostgreSQL. Two relays,
such as to two brokers, run side by side. Several instances of one relay share its aggregate types between them: each
aggregate type is published by one instance at a time.

### 1. Opt the aggregate types in, and grant the relay's role

In the application's migrations, opt each aggregate type you relay in with `Create.RelaySource`, which adds the
relay's column and index to its journal table, and grant the relay's own role with `Create.RelayAccess`:

```csharp
[Migration(20270115093000)]
public sealed class M20270115093000CreateSalesOrderJournal : Migration
{
    public override void Up()
    {
        Create.JournalTable("sales.order", role: "sales_silo");
        Create.RelaySource("sales.order");
        Create.RelayAccess("sales_relay", "sales.order");
    }

    public override void Down()
    {
        Delete.RelayAccess("sales_relay");
        Delete.RelaySource("sales.order");
        Delete.JournalTable("sales.order");
    }
}
```

- **`Create.RelayAccess` grants the tables that exist when it runs.** Call it again in every migration that adds an
  aggregate type you relay, or the relay's startup checks find the new table without the `SELECT` right.
  `Create.RelayAccess("sales_relay")`, with no aggregate type, grants every catalogued one.
- **An aggregate type that isn't opted in isn't relayed**, and appends as in version 1. One opted in later is found
  when the relay next reads the catalog, and published from its first event.
- **For a table that already holds many events**, call `Create.RelaySource` in a migration of its own, marked
  `TransactionBehavior.None`, so its index is built concurrently while appends go on. In a transaction, the index
  build blocks the table's appends until it's done.
  [Upgrading from version 1](docs/upgrading.md#opting-an-aggregate-type-in-to-the-relay) explains both, and what a
  failed build leaves behind.

The relay's role can read the journal, and write nothing but its checkpoints (see [Database roles](#database-roles)).

### 2. Register the relay

```csharp
builder.Services.AddNpgsqlDataSource(relayConnectionString, serviceKey: "relay-db");   // the relay's own role
builder.UseOrleansClient(client => client.AddMemoryStreams("orders"));                 // or a persistent provider
builder.Services.Configure<OrleansStreamPublisherOptions>(options => options.StreamProviderName = "orders");
builder.Services.AddCairnRelay("orders-to-streams", relay => relay
    .WithPublisher<OrleansStreamJournalEventPublisher>()
    .UsePostgreSql("relay-db", postgres => postgres.UseTransactionHorizon()));
builder.Services.AddHealthChecks();
```

- **The Orleans Streams publisher** publishes each aggregate's events, as `RelayedEvent`s, on one stream,
  `StreamId.Create("sales.order", "org-01/order-0001")`. Subscribe with `GetStream<RelayedEvent>`. It needs a cluster
  client or a silo in the relay's host, with the stream provider. To relay to NATS JetStream, see
  [Relaying to NATS JetStream](#relaying-to-nats-jetstream); for another broker, write an `IJournalEventPublisher`.
- **The options** are in [Configuration](#journalrelayoptions): `relay.Configure(...)` for the relay, and
  `UseTransactionHorizon(options => ...)` for the aggregate types it reads, its batch size, and how it polls.
- **The health check** is `cairn-relay:orders-to-streams` (see
  [The relay's startup checks and health](#the-relays-startup-checks-and-health)), and the telemetry is under the
  journal's names (see [The relay's telemetry](#the-relays-telemetry)).

### 3. Connect it to the primary, in session mode

The relay claims each aggregate type with a PostgreSQL session advisory lock, held on a connection of its own, and
writes its checkpoints in `relays.checkpoints`. So its connection string must reach:

- **the primary**, never a replica: the relay reads the journal where it writes its checkpoints;
- **in session mode.** A pooler that hands out connections per transaction, such as PgBouncer in transaction mode,
  breaks the lock: two instances could then publish the same aggregate type at once. Connect directly, or through a
  pooler in session mode.

### What consumers get

- **At least once.** A batch is acknowledged only after it's published, so an event can be published twice, such as
  when a relay stops between the two, or while a lost claim changes hands. **Deduplicate on `id`**, the event's
  UUIDv7.
- **In order per stream**, by the aggregate's version. While a claim changes hands, a stream's events can briefly
  arrive out of order: **order them by `aggregateversion`**. Across aggregate types there's no order.
- **As stored, never upcast.** A consumer reads the major from `type`, and runs the upcasters it needs.
- **No dead-letter queue.** A batch that fails is retried, the whole batch, with backoff, and nothing after it is
  published: an event that can never be published stops its aggregate type until it can be. It's logged, counted in
  `cairn.relay.retries`, and shows as lag. A publisher of your own can dead-letter an event itself.

### What it waits for, and what it can lose

- **Long transactions make it late, never wrong.** The relay reads only below the oldest transaction still running
  anywhere on the PostgreSQL server: a long migration, a forgotten open transaction, a prepared transaction, or one
  in another database. Until it ends, the relay publishes nothing newer. `cairn.relay.horizon.held_event.age` shows
  how long the oldest held-back event has waited, and `cairn.relay.horizon.transaction.age` how old the transaction is
  (see [The relay's telemetry](#the-relays-telemetry)). Look for an old `xact_start` in `pg_stat_activity`, or an
  entry in `pg_prepared_xacts`.
- **Memory streams aren't durable.** The Orleans Streams publisher's delivery is the stream provider's: a persistent
  provider has the event once the publish completes, while memory streams lose what's in flight when a silo stops,
  and the relay doesn't publish it again. Use a persistent provider for events that must arrive.
- **Erasure doesn't reach published events.** [Erasing an organization](#erasing-an-organization) deletes its events
  from the journal; an event erased before the relay reads it is never published. One already in a batch, such as a
  batch whose publish is being retried, may still be published. One already published is in the broker's retention
  and in whatever consumers stored: erasing it there is the application's job.

### Relaying to NATS JetStream

`Escendit.Orleans.EventSourcing.Cairn.Relay.Nats` publishes a relay's events to NATS JetStream, through the
[`Escendit.Orleans.Streaming.Nats`](https://github.com/escendit/orleans-streaming-nats) stream provider, so Orleans and
non-Orleans consumers read the same messages
([ADR 0012](docs/decisions/0012-relay-the-journal-to-nats-jetstream.md)). It's in development for version 2.

```csharp
// The relay's host: a cluster client (or a silo) with the NATS stream provider and its connection.
builder.Services.AddSingleton<INatsConnection>(_ => new NatsConnection(new NatsOpts { Url = natsUrl }));
builder.UseOrleansClient(client => client.AddNatsStreams("nats", options => options.TypePrefix = "com.example."));

builder.Services.AddNpgsqlDataSource(relayConnectionString, serviceKey: "relay-db");
builder.Services.AddCairnRelay("orders-to-nats", relay => relay
    .WithNatsStreamsPublisher("nats")
    .UsePostgreSql("relay-db", postgres => postgres.UseTransactionHorizon()));
```

- **The type prefix is the provider's.** The relay reads `NatsStreamOptions.TypePrefix` from the provider registered
  under the name, and every event type it publishes must start with it: `com.example.` for
  `com.example.sales.order.placed.v1`. Configure it the same way in every silo and client of the provider.
- **Each event is published as stored, as the provider's CloudEvent**: `id`, `source`, `type`, `time` (`occurred_at`),
  `datacontenttype`, `dataschema`, and `subject` (the aggregate id) as written, the stored bytes as `data`, and the
  extensions `organization`, `aggregatetype`, `aggregateversion`, `partitionkey`, `authtype`, `authid`, `raisedat`,
  and `recordedat`, with `dataref`, `correlationid`, `causationid`, `traceparent`, and `tracestate` when the row has
  them. The provider writes them as `ce-*` headers, and decodes the ones it doesn't know, such as `aggregateversion`,
  as strings.
- **One stream per event type and aggregate.** The event `com.example.sales.order.placed.v1` of `org-01/order-0001`
  is on the Orleans stream `StreamId.Create("sales.order.placed.v1", "org-01/order-0001")`, and the NATS subject
  `events.{partition}.org-01.sales.order.placed.v1.order-0001`. A consumer of several event types of an aggregate
  subscribes to one stream each, as `IAsyncStream<CloudEvent>`, or reads the subjects.
- **Order.** Each stream keeps its version order. An event without a stored `partitionkey` gets the provider's
  default, `{organization}/{domain}/{entity}/{aggregate-id}`, so all event types of an aggregate whose types share
  `{domain}.{entity}` are in one JetStream partition, in order. A stored `partitionkey` is kept, and puts the event in
  its own key's partition: order its events by `aggregateversion`.
- **Duplicates.** JetStream drops an event published again within the stream's `DuplicateWindow` (2 minutes by
  default), by its `id`, as when a relay publishes again after losing a claim. After it, a consumer de-duplicates on
  `id`, as for any relay.

**What the provider can't publish.** Its subjects hold the organization, the event type, and the aggregate id, so
each must fit a NATS subject. The relay checks every event of a batch first, and an event that doesn't fit throws
`RelayedEventNotPublishableException`, which names its `id`, the attribute, and why, but never the organization or
the aggregate id. Nothing of the batch is published, and **the partition stops** until the event can be published, as
for any batch that can never be published: it's logged, counted as retries, and shows as lag. Keep events inside
these rules:

- the `type` is the prefix, then exactly `{domain}.{entity}.{event}.v{major}`: `com.example.sales.order.line-added.v1`
  is fine, `com.example.sales.order.line.added.v1` isn't;
- the organization and the aggregate id are each one subject token: not empty, and no `.`, `*`, `>`, white space,
  control character, or invisible format character such as U+200B. The organization holds no `/`; the aggregate id
  may;
- every event has a `dataschema`, an absolute URI. Cairn doesn't require one, and the provider does;
- the `datacontenttype` is an RFC 2046 media type, such as `application/json`;
- an optional attribute that's set isn't blank, and a `traceparent` is W3C's `00-{trace-id}-{parent-id}-{flags}`, in
  lower-case hex, with ids that aren't all zeros, as `Activity` writes it. Cairn stores whatever `traceparent` the
  `RequestContext` holds, so a caller that sets one of its own must keep to this.

## Erasing an organization

Cairn can delete every event of one organization, from every journal table, with its snapshots, in one transaction.
The number it returns is the number of events. When to do it is the application's decision. The eraser deletes, which
the silo's role can't, so give it a data source of its own, for a role with `DELETE` (see
[Database roles](#database-roles)):

```csharp
services.AddKeyedSingleton("journal_eraser", NpgsqlDataSource.Create(eraserConnectionString));
services.AddCairnPostgreSqlJournalEraser(options => options.DataSourceKey = "journal_eraser");

// Later, with the IJournalEraser from dependency injection:
long deleted = await eraser.EraseOrganizationAsync("org-01", cancellationToken);
```

To erase the organization from some aggregate types only, list them. Each is erased as a whole, every stream of the
organization in it, with its snapshots, in one transaction; a single stream is never erased on its own:

```csharp
long deleted = await eraser.EraseOrganizationAsync("org-01", ["sales.order", "sales.invoice"], cancellationToken);
```

An empty list, or a null, blank, or invalid aggregate type, throws an `ArgumentException`. A listed aggregate type
that isn't in `journals.aggregates`, or whose row there doesn't name its table, throws an `InvalidOperationException`,
and nothing is deleted. An aggregate type listed twice is erased once. Only the listed types' tables are touched, so
the eraser's role needs `DELETE` on those only.

Stop writing for the organization first, by deactivating its grains: an event appended by a transaction that commits
after the erasure started isn't deleted.

Erasure deletes from the journal only. If you [run a relay](#running-the-relay), the organization's events already
published are in the broker, and in whatever its consumers stored: erase them there too. An event erased before the
relay reads it is never published, but one already in a batch, such as a batch whose publish is being retried, may
still be.

## Limits

- **Keys:** the organization and the aggregate id are each at most 256 bytes in UTF-8, not blank, with no NUL or lone
  surrogate. The organization holds no `/`.
- **Aggregate types:** the table name, the aggregate type with each `.` turned into `_`, matches
  `^[a-z][a-z0-9_]*$`, is at most 49 bytes, and isn't `aggregates`, `position`, or `schema_version`. So `sales.order`
  is fine, and `Sales.Order` or `schema.version` aren't.
- **Event types:** a `type` ends in `.v<major>`, with a major from 1 and no leading zero. A `dataschema` is an absolute
  URI. Neither holds white space.
- **Versions:** an aggregate's version is an `int`, as in Orleans: at most 2,147,483,647 events per aggregate.
- **Snapshots are opt-in.** Without them, every activation reads its aggregate's whole stream. On the
  [benchmark machine](docs/benchmarks.md), that's about 2.5 ms plus a few microseconds per event: 10 ms for 1,000
  events, 27 to 39 ms for 10,000. Turn on [snapshots](#snapshots) for an aggregate type whose streams get long.
- **The relay is in development for version 2** (#45), and isn't released yet. It's the only way to read the journal
  across aggregates: `position` is never exposed.
- **The relay** reads only aggregate types opted in with `Create.RelaySource`, needs a session-mode connection to the
  primary, is held back by any long transaction on the server, and has no dead-letter queue: an event that can never
  be published stops its aggregate type. It orders events per aggregate type, never across them (see
  [Running the relay](#running-the-relay)).
- **PostgreSQL only**, for the journal and the relay.
- **No import** of a log already stored under `LogStorage`.

## Versioning

The six packages share one version: the Orleans version they're built against.

| Version | What it is |
| --- | --- |
| `10.4.2` | Built against Orleans 10.4.2. |
| `10.4.2.1` | A re-release, with Cairn's own fixes, against the same Orleans. |
| `10.4.2-rc.1` | A release candidate. |

Moving from version 1 to version 2 is in [Upgrading from version 1](docs/upgrading.md): the schema `journal` of a
database created with `10.4.2-rc.1`, Cairn's new migrations, which change no journal table, opting an aggregate type
in to the relay, and what changes for grain authors and silo hosts.

Use the Cairn version that matches the Orleans version of your silo. Upgrading Orleans means upgrading Cairn to the
same version. Run Cairn's migrations before you deploy a silo of a new version: a silo stops when Cairn's schema is
older than it needs, and works with a newer one.

## Design, decisions, and benchmarks

- [Design](docs/design.md): how Cairn is built, and why.
- [Architecture decisions](docs/decisions/): the decisions taken since.
- [Upgrading from version 1](docs/upgrading.md): the migrations to run, and what changes in the code.
- [Benchmarks](docs/benchmarks.md): activation time, appends, upcasting, snapshots, and the relay, measured.

## Contributing

Read [`AGENTS.md`](AGENTS.md) first. It holds the rules for every change, by people and by coding agents alike, and
points to the guides in [`docs/agents/`](docs/agents/) for each kind of work.

- You need the .NET SDK that [`global.json`](global.json) pins, and a container runtime, such as Docker or Podman,
  for the integration tests, which start PostgreSQL with Testcontainers.
- The commands are in [Commands](docs/agents/commands.md). The full local gate is:

  ```sh
  dotnet restore --locked-mode && dotnet build -c Release && dotnet test -c Release --no-build
  ```

- A change in behaviour starts with a failing test (see [Testing](docs/agents/testing.md)).
- Work on a branch, and open a pull request against `main`. Commits are signed, and commit messages and PR titles are
  [Conventional Commits](https://www.conventionalcommits.org/en/v1.0.0/) (see [Git](docs/agents/git.md)).
- A change to how events are stored, to the conflict or upcasting rules, or to the public API needs an architecture
  decision record first (see [Architecture decisions](docs/agents/architecture-decisions.md)).

## Security

Please don't report a vulnerability in a public issue, pull request, or discussion. Report it privately, as
[`SECURITY.md`](SECURITY.md) describes.

## Licence

Cairn is licensed under the [Apache License 2.0](LICENSE).
