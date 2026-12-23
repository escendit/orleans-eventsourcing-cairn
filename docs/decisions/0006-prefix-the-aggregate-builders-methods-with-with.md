# 0006. Prefix the aggregate builder's methods with `With`

- Status: Proposed
- Date: 2026-12-23
- Issue: #59

## Context

`AddJournalAggregate<TGrain>` configures an aggregate through `JournalAggregateBuilder`, whose methods are
`Event<TEvent>(...)` and `Upcast<TFrom, TTo>(...)`. Version 2 adds snapshots to the same builder
(ADR 0004, proposed in #56 for #46), and later features may follow. Next to a call that turns snapshots on, a bare
`Event(...)` or `Upcast(...)` reads as an action, not as something added to the aggregate.

Only `10.4.2-rc.1` has been released, and both methods are still listed in `PublicAPI.Unshipped.txt`.

## Decision

Every method of `JournalAggregateBuilder` that adds a feature to the aggregate starts with `With`:

| Before | After |
| --- | --- |
| `Event<TEvent>(typeInfo, type, dataschema)` | `WithEvent<TEvent>(typeInfo, type, dataschema)` |
| `Upcast<TFrom, TTo>(typeInfo, upcast)` | `WithUpcaster<TFrom, TTo>(typeInfo, upcast)` |
| (ADR 0004) | `WithSnapshots(typeInfo, stateVersion, every)` |

```csharp
services.AddJournalAggregate<OrderGrain>(aggregate => aggregate
    .WithEvent(OrderJson.Default.OrderPlaced, "com.example.sales.order.placed.v2", "https://example.com/schemas/sales/order/placed/v2.1.json")
    .WithUpcaster<OrderPlacedV1, OrderPlaced>(OrderJson.Default.OrderPlacedV1, v1 => new OrderPlaced(v1.Amount, "EUR")));
```

The parameters and the behaviour don't change. The old names are removed, with no `[Obsolete]` alias: the API hasn't
shipped in a full release.

## Alternatives

- **Keep `Event` and `Upcast`, and add `Snapshots`.** Rejected: three verbs and a noun, and nothing that says each call
  adds to the same aggregate.
- **`WithUpcast`**, after the method's old name. Rejected: the call registers an upcaster, the thing the guides and
  the README talk about; `upcast` stays the name of its function parameter.
- **Keep the old names as `[Obsolete]` aliases** for one release. Rejected: only a release candidate has them, and an
  alias would have to be removed again before the first full release.

## Consequences

- Grain registrations written against `10.4.2-rc.1` must be renamed: a mechanical change, which the compiler points
  at.
- Every example, test, and benchmark uses the new names. A method added to the builder later starts with `With`.
