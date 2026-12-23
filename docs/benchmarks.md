# Benchmarks

BenchmarkDotNet benchmarks of Cairn's hot paths, in
[`benchmarks/Orleans/Escendit.Orleans.EventSourcing.Cairn.Benchmarks`](../benchmarks/Orleans/Escendit.Orleans.EventSourcing.Cairn.Benchmarks).
They answer how activation time grows with the length of a journal, what an append costs for one event and for a
batch, and what upcasting costs per event; and, for [snapshots](decisions/0004-store-snapshots-as-a-cache-of-state.md),
how much an activation saves with one, what a snapshot write adds to a command, what a snapshot read and write cost
by the size of the state, and how the queue of background writes holds up under a replay wave.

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
| `StoreAppendBenchmarks` | One `IJournalStore.AppendAsync` of a batch at the end of a stream, as the silo's role. | `BatchSize`: 1, 10, 100 |
| `GrainAppendBenchmarks` | One `Post(BatchSize)` command on an active grain: the Orleans call, the ids and times, serialization, the append, and confirmation. | `BatchSize`: 1, 10, 100 |
| `SnapshotActivationBenchmarks` | `ColdCall`, as in `ActivationBenchmarks`, with the aggregate taking snapshots (`every` at its default, 1,000) or not. | `Events`: 1,000, 10,000; `Start`: `Journal` (no snapshots: every event), `Snapshot` (a snapshot at the last version: no event after it), `Behind` (a snapshot 999 events back, the most `every` leaves) |
| `SnapshotAppendBenchmarks` | `Post(1)` on an active grain, as in `GrainAppendBenchmarks`, without snapshots, and with a snapshot written after every command (`every: 1`), which the command awaits. | `Snapshots`: `False`, `True` |
| `SnapshotStoreBenchmarks` | `ReadAsync`: one `IJournalSnapshotStore.ReadSnapshotAsync` of a usable snapshot, as the silo's role, without deserializing it. `WriteAsync`: one `WriteSnapshotAsync` that replaces the stored row. | `StateBytes`: 25 (the ledger's state), 65,536, 1,048,576 |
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
