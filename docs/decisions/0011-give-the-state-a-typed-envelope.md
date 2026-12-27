# 0011. Give the state a typed envelope

- Status: Accepted
- Date: 2026-12-27
- Issue: #33

## Context

A `JournaledAggregate<TState, TEvent>` folds its events with `Apply(TState, TEvent)`. So the state sees only the bare
event, and never its metadata: when it occurred, who triggered it, which call it belonged to. A state can't record
when an order was placed, or by whom.

The metadata is there all along. `Recorded<TEvent>`, the grain's log entry, carries it from the raise, and every
stored row holds it. `TransitionState` and the journal's read drop it before `Apply`.

Version 1 is out as a release candidate, and the API may still break before version 2.

## Decision

The state receives each event in a **typed envelope**, and the grain's dispatch to the state is **generated at build
time**.

- **`IJournalEnvelope<out TEvent>`** replaces `Recorded<TEvent>` as the log entry, with its class
  `JournalEnvelope<TEvent>`. The interface is covariant, and each envelope's runtime type is
  `JournalEnvelope<TRegistered>`, with the event's exact registered type. So an `OrderPlaced` arrives as an
  `IJournalEnvelope<OrderPlaced>`, which is also an `IJournalEnvelope<OrderEvent>`, and one for every type in between.
  The event registry creates each envelope through a factory captured by `WithEvent<TEvent>`, so no reflection runs.
- **The metadata is what's known when the event is raised**: `Id`, `Organization`, `Source`, `OccurredAt`,
  `RaisedAt`, `AuthType`, `AuthId`, `CorrelationId`, `CausationId`, `TraceParent`, `TraceState`. The version and
  `recorded_at` aren't in it: they don't exist yet when the event is raised, and a state that used them would fold an
  event one way when it's raised and another way when it's read back.
- **The envelope is public to build**, with `required init` for its values that are never null, so a test of a state
  can create one. Upcasters change the event and never its metadata.
- **`Source` can be set per call**, with `JournalRequestContext.SetSource`, like the actor. Without it, the silo's
  `EventJournalOptions.Source` applies. It's resolved when the event is raised, so the state sees the same value when
  the event is read back.
- **The grain's `Apply(TState, IJournalEnvelope<TEvent>)` is abstract, and a source generator writes it.** The state
  declares its own `Apply` methods, each taking an event or its envelope, at any level of the event hierarchy. The
  generator, shipped inside the `Escendit.Orleans.EventSourcing.Cairn` package, writes a `partial` grain's override: a
  `switch` from the most specific event type to the least. A missing, ambiguous, or malformed `Apply` fails the build.
  A grain may write the override itself instead.
- **`Execute` is the only way to raise.** A public envelope could be raised through Orleans' `RaiseEvent` family,
  past `Execute`'s metadata rules. So an analyzer, shipped with the generator, fails the build (`CAIRN007`) when a
  grain derived from `JournaledAggregate` calls `RaiseEvent`, `RaiseEvents`, `RaiseConditionalEvent`,
  `RaiseConditionalEvents`, or `ConfirmEvents`.

## Alternatives

- **An opt-in overload** `Apply(TState, Recorded<TEvent>)` next to the existing `Apply(TState, TEvent)`. Rejected: two
  entry points, and no typing per event, because a `Recorded<OrderEvent>` can't become a `Recorded<OrderPlaced>`.
- **Rename `Recorded<TEvent>` and replace `Apply`, without variance.** Rejected: one entry point, but a state still
  has to match on `.Event` and pass the metadata along by hand.
- **A struct view of the metadata**, built for each `Apply`. Rejected: it allocates nothing and can leave out the trace
  context, but it's a second public type, and a struct can't be variant.
- **Dispatch with `dynamic`**, as Orleans' own `TransitionState` does. Rejected: a missing `Apply` throws in the middle
  of a fold, where `Apply` must never throw, and the binder isn't safe to trim.
- **A dispatcher built with reflection at startup**, which stops the silo on a missing `Apply`. Rejected for the
  generator: the generator finds the same problems earlier, at build time and in the IDE, and needs no reflection or
  trimming annotations.
- **Hide the `RaiseEvent` family** behind `JournaledAggregate` members that are obsolete as errors. Rejected: CA1030
  reports every protected method named `Raise…`, and the rules allow no suppression. The analyzer needs neither, and
  covers `ConfirmEvents` as well.
- **A hand-written `switch` in every grain only.** Kept as the override, but not as the default: nothing checks that it
  covers every event.

## Consequences

- **Breaking.** Every grain changes its base class's `Apply`: it becomes `partial` and moves its folding to the state,
  or writes the new override. `Recorded<TEvent>` is gone.
- **A log that `LogStorage` stored with an earlier version can't be read**: its entries are `Recorded<TEvent>`. Such a
  log starts over. The journal's tables don't change.
- Cairn ships a source generator. It needs the Roslyn of the .NET 10 SDK, which Orleans 10's own generator needs
  already, and it's no runtime dependency.
- A read allocates one envelope per event. The benchmarks measure it.
- A state that copies the metadata keeps it wherever the state is kept, including the actor, which is personal data.
  Erasing an organization deletes its snapshots with its events; under `LogStorage`, the grain storage's owner erases
  it.
- An aggregate type that takes snapshots and starts using the metadata raises its `stateVersion`, or its older
  snapshots restore a state without it.
- The README, [`docs/design.md`](../design.md), and [Orleans](../agents/orleans.md) change with it.
