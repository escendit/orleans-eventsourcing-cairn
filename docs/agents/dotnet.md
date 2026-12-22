# C# and .NET

The conventions for all C# in this repository: the packages, the tests, and the benchmarks. Orleans-specific rules
are in [Orleans](orleans.md), and test rules in [Testing](testing.md).

## Who does the work

- **Claude Code:** delegate C# work to the `csharp-developer` subagent (`.claude/agents/csharp-developer.md`), and
  Orleans design to `orleans-specialist` (see [Orleans](orleans.md#who-does-the-work)).
- **Other agents (Codex, Copilot, Cursor, …):** follow this guide, and read `.claude/agents/csharp-developer.md` for
  the repository overrides it applies.
- Work is split by concern, not by file. `csharp-developer` may write Orleans code inside an existing design, and
  applies [Orleans](orleans.md) when it does.

## Files

- UTF-8 with BOM (`.editorconfig`), file-scoped namespaces, and `using` directives inside the namespace.
- Every C# file starts with the licence header:

  ```csharp
  // Licensed to the Escendit GmbH under one or more agreements.
  // The Escendit GmbH licenses this file to you under the Apache License 2.0.
  ```

- One public type per file, named after the type. Folders follow concerns (`Journal/`, `Upcasting/`), and the
  namespace follows the folder.

## `global::Orleans`

Inside an `Escendit.Orleans.*` namespace, `Orleans.X` resolves to `Escendit.Orleans.X` first, so a reference to the
Orleans framework can silently bind to the wrong namespace or fail to compile. Write Orleans types with the
`global::` alias, in `using` directives and in qualified names:

```csharp
namespace Escendit.Orleans.EventSourcing.Cairn;

using global::Orleans.EventSourcing;
using global::Orleans.EventSourcing.CustomStorage;
```

The same goes for a qualified name in code: `typeof(global::Orleans.EventSourcing.JournaledGrain<,>)`. This applies to every `Orleans.*` namespace, including `Orleans.TestingHost` in the tests.

## Analyzers

- The build runs the .NET analyzers, StyleCop, and the xUnit analyzers, with warnings as errors (see
  [Build](build.md#build-configuration)). A build with a warning is a failed build.
- Fix the code, not the analyzer. A suppression is only for a false positive: local, with a `Justification`, and
  explained in the PR (see [Security → Rules for agents](security.md#rules-for-agents)).
- `ConfigureAwait(false)` is off (CA2007): Cairn's code runs on the Orleans scheduler.

## Public API

- Each package is a NuGet package, so every public type and member is API surface. Keep it small, prefer `internal`
  (the test project sees internals through `InternalsVisibleTo`), and seal classes that aren't designed for
  inheritance.
- Every public type and member has XML documentation.
- A new or changed public API adds its lines to the package's `PublicAPI.Unshipped.txt` in the same change. A
  removed or changed shipped API is a breaking change (`!` and a `BREAKING CHANGE:` footer).
- Validate arguments at the public boundary, with `ArgumentNullException.ThrowIfNull` and friends.

## Code

- Use current C#: primary constructors, collection expressions, `required` members, records for data, pattern
  matching, and raw string literals for SQL.
- Nullable is on. Don't use `!` to silence a warning you could fix.
- Async all the way: `CancellationToken` on every async signature, passed through the whole chain. Never block on a
  task (`.Result`, `.Wait()`, `GetAwaiter().GetResult()`). Use `ValueTask` only on hot paths that usually complete
  synchronously.
- Stream reads with `IAsyncEnumerable<T>` instead of buffering a whole aggregate.
- **Time and IDs** come from an injected `TimeProvider` and ID generator. Never call `DateTime.UtcNow`,
  `DateTimeOffset.UtcNow`, `Guid.NewGuid`, or `Random` in the packages (see [Orleans](orleans.md#time-and-ids)).
- **Configuration** uses the Options pattern with validation, checked at startup, and is registered through builder
  extension methods (`ISiloBuilder`, `IServiceCollection`). Options never hold credentials.
- **Serialization** of event data uses System.Text.Json with source generation (`JsonTypeInfo<T>`), never
  reflection-based serialization.
- **SQL** uses parameters for every value, and raw string literals for the statement. Table names follow
  [Security → Rules for agents](security.md#rules-for-agents).
- **Logging** uses `LoggerMessage` source generation, and never logs event `data`, connection strings, or other
  personal data.
- **Telemetry** goes through `Diagnostics/JournalTelemetry`: spans from its `ActivitySource`, metrics from a `Meter`
  made by the silo's `IMeterFactory`, both named by `CairnTelemetry`. Tags hold the aggregate type and other values
  with few distinct values, never the organization, the aggregate id, `data`, or an exception's message. A new span,
  instrument, or tag is documented in the README's [Telemetry](../../README.md#telemetry) section.
