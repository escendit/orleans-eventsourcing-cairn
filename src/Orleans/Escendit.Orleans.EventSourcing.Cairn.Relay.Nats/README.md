# Escendit.Orleans.EventSourcing.Cairn.Relay.Nats

The NATS JetStream publisher of `Escendit.Orleans.EventSourcing.Cairn.Relay`. It publishes each relayed event through
the `Escendit.Orleans.Streaming.Nats` stream provider, as the provider's CloudEvent, on the provider's stream, as
stored and never upcast.

**In development for version 2.** The design is in
[ADR 0012](https://github.com/escendit/orleans-eventsourcing-cairn/blob/main/docs/decisions/0012-relay-the-journal-to-nats-jetstream.md).

The documentation is in the [repository's README](https://github.com/escendit/orleans-eventsourcing-cairn/blob/main/README.md).
