# Benchmarks

BenchmarkDotNet benchmarks of Cairn's hot paths, in
[`benchmarks/Orleans/Escendit.Orleans.EventSourcing.Cairn.Benchmarks`](../benchmarks/Orleans/Escendit.Orleans.EventSourcing.Cairn.Benchmarks).
They answer how activation time grows with the length of a journal, what an append costs for one event and for a
batch, and what upcasting costs per event; for [snapshots](decisions/0004-store-snapshots-as-a-cache-of-state.md),
how much an activation saves with one, what a snapshot write adds to a command, what a snapshot read and write cost
by the size of the state, and how the queue of background writes holds up under a replay wave; and, for the
[relay](decisions/0007-relay-the-journal-through-a-strategy.md), what its schema adds to an append, and how fast it
publishes.

CI builds them and never runs them. They're a baseline to compare against, measured the same way, not a guarantee:
the numbers depend on the machine, and on the container runtime's disk.

## What they measure

Every benchmark that needs a database starts PostgreSQL in a container with Testcontainers, using the image the
integration tests pin, and migrates it as an application would: Cairn's migrations, then the journal table of the
benchmark aggregate, granted to the role the silo runs as. A benchmark process runs one case, so every case gets a
database of its own.

The benchmark aggregate, `bench.ledger` (`Ledger/`), is built for measuring:

- Its state is a count and a sum, so the fold costs next to nothing, and the numbers are Cairn's.
- Its event types are stored at different distances from their current major: `posted.v1` is current (no upcaster),
  `noted.v1` is one step from `noted.v2`, and `moved.v1` is three steps from `moved.v4`. Each holds the same amount
  and memo, so every stored event is the same size (about 70 bytes of JSON).
- `Post(count)` raises `count` events in one command: one conditional raise, and one append.

| Class | What one operation is | Parameters |
| --- | --- | --- |
| `ActivationBenchmarks` | `ColdCall`: a call on a deactivated grain, which activates it: it reads, deserializes, and folds every event of its stream. `WarmCall`, the baseline: the same call on the active grain, timed over 1,000 calls in a row and reported per call. | `Events`: 10, 100, 1,000, 10,000 |
| `UpcastingActivationBenchmarks` | `ColdCall` on a stream whose events are stored 0, 1, or 3 majors back, so every read upcasts them. | `Steps`: 0, 1, 3; `Events`: 1,000 |
| `UpcastingBenchmarks` | Reading one stored event into its current shape with the aggregate's event registry, as an activation does for each event, with no database. Results are per event. | 0 (baseline), 1, and 3 steps |
| `StoreAppendBenchmarks` | One `IJournalStore.AppendAsync` of a batch at the end of a stream, as the silo's role. `AppendAsync` appends to the table opted in with `Create.RelaySource`; `AppendWithoutRelaySchemaAsync`, the baseline, to the table without the relay's `transaction_id` column and `_relay_idx` index, as in version 1, so the ratio is the relay's budget. | `BatchSize`: 1, 10, 100 |
| `GrainAppendBenchmarks` | One `Post(BatchSize)` command on an active grain: the Orleans call, the ids and times, serialization, the append, and confirmation. `PostAsync` with the relay's schema; `PostWithoutRelaySchemaAsync`, the baseline, without. | `BatchSize`: 1, 10, 100 |
| `SnapshotActivationBenchmarks` | `ColdCall`, as in `ActivationBenchmarks`, with the aggregate taking snapshots (`every` at its default, 1,000) or not. | `Events`: 1,000, 10,000; `Start`: `Journal` (no snapshots: every event), `Snapshot` (a snapshot at the last version: no event after it), `Behind` (a snapshot 999 events back, the most `every` leaves) |
| `SnapshotAppendBenchmarks` | `Post(1)` on an active grain, as in `GrainAppendBenchmarks`, without snapshots, and with a snapshot written after every command (`every: 1`), which the command awaits. | `Snapshots`: `False`, `True` |
| `SnapshotStoreBenchmarks` | `ReadAsync`: one `IJournalSnapshotStore.ReadSnapshotAsync` of a usable snapshot, as the silo's role, without deserializing it. `WriteAsync`: one `WriteSnapshotAsync` that replaces the stored row. | `StateBytes`: 25 (the ledger's state), 65,536, 1,048,576 |
| `RelayThroughputBenchmarks` | A [relay](decisions/0007-relay-the-journal-through-a-strategy.md), added with `AddCairnRelay` and the transaction horizon, publishes a journal of 10,000 events in 100 streams from its first checkpoint, as the relay's role, to a publisher that takes every batch at once: its startup checks, its claim, every read, and every checkpoint. | `BatchSize`: 100 (the default), 1,000 |
| `SnapshotQueueBenchmarks` | A replay wave: 200 streams of 1,000 events, none with a snapshot, activated at once, so each queues a background snapshot write. `Activate` times the activations; `ActivateAndDrain` waits until every write is written or dropped. | `SnapshotWriters`: 1, 2, 4; `SnapshotQueueCapacity`: 64, 1,024 |

Some details matter when you read the results:

- A cold call deactivates the grain in an iteration setup, outside the measured time, so each iteration is one call.
  BenchmarkDotNet warns that such iterations are short. That's expected. The warm call runs the same job (one
  invocation per iteration, with 1,000 calls in it), so BenchmarkDotNet reports the cold call's ratio to it. The ratio
  is noisy, because the warm call's own spread goes into it: read the means.
- The append benchmarks append to one stream that grows through the run, as a busy aggregate's stream does. The
  store benchmark builds its batch of `JournalEvent`s (ids and times) inside the measured call.
- The append results are per write. Divide by the batch size for the cost per event.
- The snapshot benchmarks write their snapshots with the ledger's state version and state hash, as the silo would.
  `SnapshotActivationBenchmarks` never writes one while it measures: after a snapshot, fewer than `every` events are
  read, and without snapshots, none is taken.
- `SnapshotStoreBenchmarks`' large states are order lines with values of their own, so PostgreSQL compresses them
  (TOAST) about as it would a real state. Each write alternates the state hash, so the upsert always replaces the row.
- The benchmark application opts `bench.ledger` in to the relay with `Create.RelaySource`, in a migration of its own,
  as an application that relays it would. Without the relay's schema, the setup stops the application's migrations
  before that one, so the table is version 1's: the append path of an aggregate type that isn't relayed, the baseline
  of the relay's budget ([ADR 0007](decisions/0007-relay-the-journal-through-a-strategy.md),
  [ADR 0009](decisions/0009-make-the-relays-schema-opt-in-per-aggregate-type.md)). The silo never reads or writes the
  column, so nothing else changes. The other benchmarks use the table opted in.
- `RelayThroughputBenchmarks` runs 1 warm-up and 10 iterations, one whole journal each. The iteration setup deletes the
  checkpoint and builds a new relay, outside the measured time; the startup checks and the claim (a few milliseconds)
  are in it. An operation ends once the relay's checkpoint is at the last event, asked of the database without a
  delay after the last publish, so the last checkpoint is in it too.
- `SnapshotQueueBenchmarks` runs 1 warm-up and 10 iterations, one wave each: a wave takes seconds. The iteration
  setup deactivates every grain and deletes every snapshot, outside the measured time. It counts the background writes
  from the silo's `cairn.snapshot.writes` metric, never on a delay, and writes the number dropped to the log as
  `// Snapshot queue: …` after each case.

## Running them

They need a container runtime, as the [integration tests](agents/commands.md#integration-tests) do. The commands are
in [Commands](agents/commands.md#benchmarks). With rootless Podman:

```sh
DOCKER_HOST=unix://$XDG_RUNTIME_DIR/podman/podman.sock TESTCONTAINERS_RYUK_DISABLED=true \
  dotnet run -c Release --project benchmarks/Orleans/Escendit.Orleans.EventSourcing.Cairn.Benchmarks -- \
  --filter '*' --artifacts "$(mktemp -d)"
```

- `--filter '*ActivationBenchmarks*'` runs one class, and `--filter '*'` runs all of them (13 minutes on the machine
  below).
- `--job dry` runs each case once, to check that they all run. Its numbers mean nothing.
- The results go to the `--artifacts` directory, outside the repository. Don't commit them.
- Without Ryuk, a killed run can leave PostgreSQL containers running. Find them with `podman ps -a`, and remove only
  those with `podman rm -f <id>`.

## Results

The first set, measured on 2026-12-22 with the default BenchmarkDotNet job, from the commit that added the benchmarks.

| | |
| --- | --- |
| Machine | A virtual machine (QEMU): 4 virtual CPUs (`QEMU Virtual CPU version 2.5+`, 2.50 GHz), 4 GB of memory |
| OS | Fedora Linux 45 (Server Edition), kernel 7.3.8 |
| .NET | SDK 10.0.404, runtime 10.0.15, X64 RyuJIT x86-64-v3 |
| BenchmarkDotNet | 0.15.8, default job |
| PostgreSQL | 18.7 (`postgres:18.7-alpine`, the pinned digest), in rootless Podman 6.2.1 on the same machine |

A small virtual machine with the database on the same cores is a noisy place to measure: read the numbers as a
baseline to compare against on the same machine, not as what a production silo does.

### Activation time against journal length

| Events | Cold call: mean | Cold call: median | StdDev | Allocated | Warm call: mean |
| ---: | ---: | ---: | ---: | ---: | ---: |
| 10 | 2.51 ms | 2.46 ms | 0.36 ms | 44 KB | 21.0 µs |
| 100 | 3.16 ms | 3.14 ms | 0.48 ms | 218 KB | 22.5 µs |
| 1,000 | 10.60 ms | 10.40 ms | 1.53 ms | 1,956 KB | 23.2 µs |
| 10,000 | 38.90 ms | 27.12 ms | 20.77 ms | 18,852 KB | 25.7 µs |

- An activation has a fixed cost of about 2.5 ms: the activation itself and a query. Up to a few hundred events, the
  length of the journal hardly shows.
- Past that, it's the events: about 2 KB allocated, and a few microseconds, per event. 1,000 events activate in about
  10 ms, and 10,000 in 27 to 39 ms, with a wide spread from garbage collection (19 MB allocated per activation).
- So snapshots are worth considering for streams of thousands of events, or tens of thousands, depending on how
  much activation time an application accepts. Below a thousand events, they would save little.

### Append throughput

| Events per write | Store: per write | Store: per event | Grain: per command | Grain: per event |
| ---: | ---: | ---: | ---: | ---: |
| 1 | 712 µs | 712 µs | 868 µs | 868 µs |
| 10 | 2,050 µs | 205 µs | 2,255 µs | 226 µs |
| 100 | 14,381 µs | 144 µs | 14,647 µs | 146 µs |

- One write costs about 0.7 ms however small it is, so batching pays: 10 events in one write cost about a quarter
  per event of what single writes do, and 100 events about a fifth.
- Past 10 events a write, the cost is mostly per event (about 140 µs each here), so larger batches gain less.
- The grain adds about 0.15 to 0.3 ms per command to the store's cost: the Orleans call, the ids and times,
  serialization, and confirmation.
- BenchmarkDotNet found the store's single-event writes bimodal (mValue 3.62).

### Upcasting cost per event

With no database (`UpcastingBenchmarks`), per event:

| Stored major | Mean | StdDev | Ratio | Allocated |
| --- | ---: | ---: | ---: | ---: |
| Current (`posted.v1`), the baseline | 241.7 ns | 9.2 ns | 1.00 | 296 B |
| One step back (`noted.v1`) | 230.8 ns | 12.7 ns | 0.96 | 336 B |
| Three steps back (`moved.v1`) | 258.8 ns | 16.9 ns | 1.07 | 424 B |

In an activation of 1,000 events (`UpcastingActivationBenchmarks`):

| Stored major | Mean | StdDev | Allocated |
| --- | ---: | ---: | ---: |
| Current | 9.03 ms | 0.95 ms | 1.91 MB |
| One step back | 9.57 ms | 1.18 ms | 1.98 MB |
| Three steps back | 11.21 ms | 1.65 ms | 2.06 MB |

- Reading an event costs about a quarter of a microsecond, almost all of it deserialization. A step of upcasting
  adds an object (about 40 bytes) and a few nanoseconds: one step is within the noise, and three add about 7 %.
- In an activation, the differences are within the spread of the measurements (BenchmarkDotNet found them
  multimodal). Next to the database read, upcasting doesn't show up as a cost of its own.

## Results: snapshots

The second set, measured on 2026-12-23 with the default BenchmarkDotNet job (`SnapshotQueueBenchmarks`: 1 warm-up and
10 iterations), from the commit that added the snapshot benchmarks, on the same machine, .NET, BenchmarkDotNet, and
PostgreSQL as the first set. `--filter '*Snapshot*'` ran in 17 minutes.

### Activation with and without a snapshot

`every` is at its default, 1,000.

| Events | Start | Mean | Median | StdDev | Allocated |
| ---: | --- | ---: | ---: | ---: | ---: |
| 1,000 | No snapshots (`Journal`) | 9.45 ms | 9.26 ms | 1.28 ms | 1,956 KB |
| 1,000 | A snapshot at the last version (`Snapshot`) | 2.59 ms | 2.57 ms | 0.36 ms | 30 KB |
| 1,000 | A snapshot 999 events back (`Behind`) | 12.01 ms | 11.74 ms | 1.66 ms | 1,958 KB |
| 10,000 | No snapshots (`Journal`) | 38.90 ms | 24.58 ms | 23.38 ms | 18,854 KB |
| 10,000 | A snapshot at the last version (`Snapshot`) | 3.70 ms | 3.61 ms | 0.47 ms | 30 KB |
| 10,000 | A snapshot 999 events back (`Behind`) | 10.25 ms | 10.05 ms | 1.30 ms | 1,959 KB |

- **From a snapshot, an activation costs about what an activation of a short stream does**: 2.6 to 3.7 ms, against
  9.5 ms for 1,000 events and 25 to 39 ms for 10,000 without one. Its allocations no longer grow with the stream.
- **The worst case `every` allows**, 999 events after the snapshot, costs about what 1,000 events cost without one,
  10 to 12 ms, however long the stream is: so with `every` at 1,000, no activation is much slower than a 1,000-event
  stream is in version 1, as [ADR 0004](decisions/0004-store-snapshots-as-a-cache-of-state.md) expects. On average,
  an activation reads half of `every`.
- At 1,000 events, `Behind` is a snapshot at version 1 and 999 events: the snapshot read buys nothing there, and adds
  its own cost (about 0.5 ms, below) and noise.
- BenchmarkDotNet found two of the cases multimodal (mValue 3.1). The 10,000-event replay keeps the wide spread of the
  first set, from garbage collection.

### What a snapshot write adds to a command

| Command | Mean | StdDev | Allocated |
| --- | ---: | ---: | ---: |
| `Post(1)`, without snapshots | 869 µs | 51 µs | 17.8 KB |
| `Post(1)`, with a snapshot after every command (`every: 1`) | 1,363 µs | 59 µs | 22.1 KB |

- A snapshot write adds about 0.5 ms to the command that awaits it, about what the store's own write costs (below),
  and a little less than the 0.7 ms of an append the ADR assumed.
- With `every` at 1,000, one command in 1,000 pays it: about 0.5 µs per command on average.

### Snapshot read and write by state size

As the silo's role, at the store, without deserializing the state:

| State's JSON | Read: mean | Read: allocated | Write: mean | Write: allocated |
| ---: | ---: | ---: | ---: | ---: |
| 21 B (the ledger's state, `StateBytes` 25) | 536 µs | 3.2 KB | 492 µs | 3.4 KB |
| 64 KB | 678 µs | 67 KB | 1,702 µs | 67 KB |
| 1 MB | 3,211 µs | 1,029 KB | 17,484 µs | 1,028 KB |

- A small snapshot costs one round trip, about 0.5 ms, to read or to write. That's the fixed cost an activation from a
  snapshot adds, along with deserializing the state.
- Reads grow slowly with the state: 1 MB reads in 3.2 ms, still less than replaying 1,000 events.
- Writes grow faster, as PostgreSQL compresses and stores the value (TOAST): 1.7 ms for 64 KB, 17 ms for 1 MB. After a
  command, that's awaited once every `every` commands; a large state that's written often is a reason to raise
  `every`, not to lower it.

### Background writes under a replay wave

200 streams of 1,000 events, none with a snapshot, activated at once, so 200 background writes are queued:

| Writers | Capacity | `Activate`: mean | `ActivateAndDrain`: mean | StdDev | Writes dropped |
| ---: | ---: | ---: | ---: | ---: | ---: |
| 1 | 64 | 758 ms | 710 ms | 197 to 206 ms | 60 to 61 % |
| 1 | 1,024 | 689 ms | 809 ms | 188 to 213 ms | 0 |
| 2 | 64 | 795 ms | 749 ms | 103 to 133 ms | 52 to 54 % |
| 2 (the default) | 1,024 (the default) | 676 ms | 744 ms | 200 to 212 ms | 0 |
| 4 | 64 | 888 ms | 744 ms | 131 to 154 ms | 45 to 47 % |
| 4 | 1,024 | 777 ms | 850 ms | 194 to 219 ms | 0 |

The share dropped is over the 12 waves (warm-up included) of each of the two benchmarks.

- **A wave of 200 activations takes about 0.7 to 0.9 s here**, mostly the 200,000 events it replays. Waiting for the
  queue to drain adds less than the spread of the measurements, and the number of writers doesn't change the wave's
  time within it: the writes, about 0.5 ms each, are a small load next to the replays.
- **A queue of 64 drops about half of the wave's writes**, fewer with more writers, as 200 activations queue them
  faster than they're written. Those streams replay again on their next activation, and queue their write again then.
- **The default capacity of 1,024 dropped none.** A wave larger than the queue plus what its writers drain meanwhile
  would drop some, which costs replays, never events.
- The drain time of 5 seconds covers thousands of queued writes at 0.5 ms each with 2 writers; waiting for this
  wave's 200 added less than the spread of the measurements.


## Results: relay

The third set, measured on 2026-12-24 with the default BenchmarkDotNet job (`RelayThroughputBenchmarks`: 1 warm-up and
10 iterations), from the branch that added the relay benchmarks, on the same machine, .NET, BenchmarkDotNet, and
PostgreSQL as the first set. `--filter '*StoreAppendBenchmarks*' '*GrainAppendBenchmarks*' '*RelayThroughputBenchmarks*'`
ran in 12 minutes.

### The append path with and without the relay's schema

"v1" is version 1's table, measured in the same run; "relay's schema" has the relay's `transaction_id` column and
`_relay_idx` index. The budget is ADR 0007's. This run had them as a `RelaySchema` parameter, `False` and `True`,
before they became the two methods of each class, with the same setup and the same measured code.

| Events per write | Store: v1 | Store: relay's schema | Change | Budget | Grain: v1 | Grain: relay's schema | Change |
| ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| 1 | 694 µs | 694 µs | +0.1 % | 783 µs | 826 µs | 852 µs | +3.1 % |
| 10 | 1,987 µs | 2,010 µs | +1.1 % | 2,255 µs | 2,219 µs | 2,285 µs | +3.0 % |
| 100 | 13,017 µs | 14,561 µs | +11.9 % | 15,819 µs | 14,273 µs | 14,845 µs | +4.0 % |

- **Every case is within the ADR's figures**, which are 10 % over the first set's version-1 results. Against version 1
  measured in this run, which was faster than in the first set at 100 events, the store's 100-event writes are 11.9 %
  slower (medians 12,849 µs and 14,397 µs), above 10 %; 1 and 10 events are within the noise.
- What the schema adds grows with the events a write holds, as an index entry per event would: about 15 µs per event
  at 100 events, too little to show at 1 or 10 next to the round trip.
- The grain adds 3 to 4 %, within its spread (StdDev 2 to 8 %). BenchmarkDotNet found the store's distributions
  bimodal in one case (mValue 3.24), and the grain's possibly multimodal in two (2.83 and 3.04).

A second run of the store, the same day on the same machine, with the two methods and BenchmarkDotNet's ratio,
`--filter '*StoreAppendBenchmarks*'`, in 6 minutes:

| Events per write | Store: v1 | Store: relay's schema | Change | Ratio | StdDev of each |
| ---: | ---: | ---: | ---: | ---: | ---: |
| 1 | 720.5 µs | 720.6 µs | +0.0 % | 1.00 | 2 to 4 % |
| 10 | 2,028.1 µs | 2,038.9 µs | +0.5 % | 1.01 | 6 to 7 % |
| 100 | 14,393.2 µs | 14,864.1 µs | +3.3 % | 1.04 | 8 to 10 % |

- **Every case is within 10 % of version 1 measured in the same run**, and within the ADR's figures. At 100 events
  the medians are 14,359 µs and 14,706 µs (+2.4 %).
- The first run's 11.9 % at 100 events doesn't repeat. Each method starts its own PostgreSQL container, and at 100
  events the spread of one method, 8 to 10 %, is about the budget itself, so one run can't tell 4 % from 12 %.
  BenchmarkDotNet again found two of the distributions bimodal (mValue 3.48 and 3.58).
- So the first run's "about 15 µs per event" is noise, not the index. A check with `pgbench` against one PostgreSQL,
  outside the suite, agrees: transactions of 100 guarded inserts, alternated six times for 20 seconds each, at
  1.1 million rows, took 15.89 ms on average without the column and its index, and 15.95 ms with them (+0.4 %).

### Relay throughput

10,000 events in 100 streams, from the first checkpoint to the last, as the relay's role:

| `BatchSize` | Mean | StdDev | Per event | Events per second |
| ---: | ---: | ---: | ---: | ---: |
| 100 (the default) | 157.9 ms | 7.1 ms | 15.8 µs | about 63,000 |
| 1,000 | 108.8 ms | 9.6 ms | 10.9 µs | about 92,000 |

- With a publisher that costs nothing, the relay reads and checkpoints the journal at tens of thousands of events per
  second: a broker, not the relay, sets the pace.
- A larger batch saves a round trip and a checkpoint per batch: 1,000 events a read is about a third faster than 100.
- Both include the startup checks and the claim, a few milliseconds. The shortest iteration was 99 ms, just under
  BenchmarkDotNet's recommended 100 ms.

### Relay throughput with `RelayBatch.HasMore`

The fourth set, measured on 2026-12-26 with the same job, machine, .NET, BenchmarkDotNet, and PostgreSQL as the third,
before and after [ADR 0010](decisions/0010-report-a-relays-lag-until-it-catches-up.md): the transaction horizon reads
one row more than `BatchSize` to set `HasMore`, and the relay keeps each partition's lag after each batch. "main" is
the commit before it, in a worktree of its own. `--filter '*RelayThroughputBenchmarks*'` ran three times on each side,
alternating, about 30 seconds a run:

| `BatchSize` | main: three runs | `HasMore`: three runs | Mean of the means | StdDev of each |
| ---: | ---: | ---: | ---: | ---: |
| 100 (the default) | 156.7, 161.4, 170.2 ms | 170.4, 165.8, 181.5 ms | 162.8 → 172.6 ms (+6.0 %) | 6 to 14 % |
| 1,000 | 125.2, 124.8, 120.8 ms | 115.6, 135.9, 125.1 ms | 123.6 → 125.5 ms (+1.6 %) | 7 to 18 % |

- At 1,000 events a batch, the change is within the noise.
- At 100, `HasMore` was slower in each of the three pairs (+8.8 %, +2.7 %, +6.6 %), but each difference is within the
  runs' error margins (±17 to 38 ms), so three runs can't tell a cost from noise. The extra row is 1 % more rows read
  at 100 and 0.1 % at 1,000, which is what the change should cost; a cost near 6 % would need a profile to explain.
- main measured as the third set did at 100 (162.8 ms against 157.9 ms), but 14 % slower at 1,000 (123.6 ms against
  108.8 ms): compare sets measured the same day, not across days.

### Relay throughput with the horizon measured while behind

The fifth set, measured on 2026-12-26 with the same job, machine, .NET, BenchmarkDotNet, and PostgreSQL as the fourth,
before and after #73: the transaction horizon measures its gauges after every read, at most once per `PollMaxDelay`,
not only after a read that reaches the horizon. "main" is the commit before it, in a worktree of its own.
`--filter '*RelayThroughputBenchmarks*'` ran three times on each side, alternating, about 30 seconds a run:

| `BatchSize` | main: three runs | measured while behind: three runs | Mean of the means | StdDev of each |
| ---: | ---: | ---: | ---: | ---: |
| 100 (the default) | 165.9, 195.1, 181.1 ms | 184.0, 193.5, 173.5 ms | 180.7 → 183.7 ms (+1.6 %) | 6 to 13 % |
| 1,000 | 127.2, 126.6, 147.0 ms | 115.9, 115.4, 113.7 ms | 133.6 → 115.0 ms (−13.9 %) | 6 to 11 % |

- At 100 events a batch, the change is within the noise: the pairs differ by +10.9 %, −0.8 %, and −4.2 %.
- At 1,000, the branch was faster in each of the three pairs, but the change can't explain it: an iteration takes well
  under `PollMaxDelay` (5 s), so both sides measure once in it, main on the last read and the branch on the first.
  main's third run (147.0 ms) is the slowest of the six, and main at 1,000 has measured from 108.8 to 147.0 ms across
  the sets, so read it as noise.
- So this benchmark shows the throughput path didn't regress. It can't show what measuring costs during a backlog
  longer than `PollMaxDelay`: one round trip of two short statements per `PollMaxDelay`, about 1 ms in 5 s.

### Relay throughput with the horizon measured while a batch is held

The sixth set, measured on 2026-12-26 with the same job, machine, .NET, BenchmarkDotNet, and PostgreSQL as the fifth,
before and after #77: while the relay holds a batch it read, such as while it retries the batch's publish, the
transaction horizon waits `PollMaxDelay` and measures its gauges, until the relay asks for the next batch. "main" is
the commit before it, in a worktree of its own. `--filter '*RelayThroughputBenchmarks*'` ran three times on each side,
alternating, about 15 seconds a run:

| `BatchSize` | main: three runs | measured while held: three runs | Mean of the means | StdDev of each |
| ---: | ---: | ---: | ---: | ---: |
| 100 (the default) | 170.0, 181.1, 170.1 ms | 194.9, 168.1, 178.4 ms | 173.7 → 180.5 ms (+3.9 %) | 6 to 12 % |
| 1,000 | 142.0, 124.2, 133.5 ms | 127.7, 135.3, 121.5 ms | 133.2 → 128.2 ms (−3.8 %) | 7 to 16 % |

- Both are within the noise: the pairs differ by +14.6 %, −7.2 %, and +4.9 % at 100 events a batch, and by −10.1 %,
  +8.9 %, and −9.0 % at 1,000, and each difference is within the runs' error margins (±15 to 33 ms).
- The benchmark's publisher takes every batch at once, and an iteration is far shorter than `PollMaxDelay` (5 s), so
  the held batch's wait never ends in a measure: what the change adds to each batch is one timer and one linked
  cancellation token, started and cancelled.
- So this benchmark shows the throughput path didn't regress. It can't show what measuring costs while a publish is
  retried: one round trip of two short statements per `PollMaxDelay`, as during a backlog.
