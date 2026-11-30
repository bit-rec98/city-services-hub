# ADR-002: Event bus technology

## Status

Accepted. Decided by the project owner after reviewing the options below; implemented on branch `feat/event-bus-redis-streams`. The previous proposal (status "Proposed") is superseded by this text. For how the bus works, see [docs/EVENTS.md](../../EVENTS.md).

## Context

The project documentation has described asynchronous communication between services as a goal, but there was none:

- `RedisEventBus` (Redis Pub/Sub) existed in Medical Appointments but was not registered in dependency injection, and no active code path called it.
- Domain events were raised by the aggregates but never dispatched or published.
- `docker-compose.yml` provisioned RabbitMQ, which no code used. Earlier documentation listed RabbitMQ as the broker.
- There were no event consumers. The first realistic consumer is Notifications reacting to appointment events (created, confirmed, cancelled).
- Duplicate abstractions existed in `src/BuildingBlocks/EventBus` and `src/Shared/Events`.

The project is currently a demo: the priority is a small, free, easy-to-run stack that still demonstrates reliable asynchronous messaging.

## Decision

Use **Redis Streams** as the event bus, behind the `IEventBus` abstraction in `src/BuildingBlocks/EventBus`.

- Producers append integration events to one stream per topic (`events:<topic>`, for example `events:appointments`) with `XADD` and an approximate maximum length.
- Each consuming service reads with its own **consumer group** (`XREADGROUP`), acknowledges after the handler succeeds (`XACK`), re-claims messages that stay unacknowledged (`XAUTOCLAIM`), and moves a message to a dead-letter stream (`events:<topic>:dead`) after a maximum number of delivery attempts.
- Delivery is **at-least-once**: handlers must be idempotent.
- Publishing is **best effort**: if Redis is unavailable the failure is logged and the business operation is not rolled back. There is no outbox yet.
- Redis is the only broker. RabbitMQ is removed from `docker-compose.yml`, `.env.example` and the documentation, and the unused `RabbitMQ.Client` package is removed.
- Redis requires a password (`REDIS_PASSWORD`) in Docker Compose now that it carries events as well as cache.
- The duplicate abstractions are consolidated into `src/BuildingBlocks/EventBus`: the unused `RedisEventBus` in Medical Appointments and the `src/Shared/Events` event types are removed.
- Integration event contracts live in `src/BuildingBlocks/EventBus/Contracts` and are shared by producers and consumers; they are the public message format.

## Alternatives Considered

- **Redis Pub/Sub** (what the code used). Fire-and-forget: messages are lost if a subscriber is down, with no acknowledgements or retries. Not acceptable for notifications that must be delivered.
- **RabbitMQ.** Durable queues, acknowledgements, retries and dead-lettering, and a broker that is easy to recognize. It would add a second infrastructure component to run, secure and document, with a client library, for a demo that already runs Redis. Not chosen; it remains the better option if routing needs grow (many consumers, complex topologies) or if Redis stops being a suitable broker.
- **Do not introduce a bus yet.** Cheapest, but it would leave the event-driven design as a claim without code.

## Consequences

- No new infrastructure; one fewer container and two fewer secrets.
- Messages survive a consumer outage and can be retried, with a visible dead-letter stream. They are only as durable as the Redis persistence configuration (the compose file mounts a volume; the default RDB snapshots can lose the most recent writes on a crash).
- Consumers can receive the same event more than once (retries, claims after a crash). The Notifications handlers deduplicate by appointment, event type and channel.
- Because there is no outbox, an event can be lost if the process dies between saving the aggregate and publishing, or if Redis is down at that moment. This is accepted for the demo. Adopting an outbox is the path if it must not happen.
- Streams are trimmed to an approximate maximum length, so the history is bounded and is not an event store.
- Ordering is guaranteed per stream, but not across retries of a failed message.
- A new consumer group starts from the beginning of the stream (the retained history), so a service added later processes past events; its handlers must tolerate that.
- Event schemas are public contracts: add fields compatibly, and introduce a new event type rather than changing the meaning of an existing one.

## References

- [docs/EVENTS.md](../../EVENTS.md) (design and operation)
- `src/BuildingBlocks/EventBus/`
- Redis Streams: https://redis.io/docs/latest/develop/data-types/streams/
