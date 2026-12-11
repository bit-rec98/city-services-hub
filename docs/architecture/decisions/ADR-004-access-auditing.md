# ADR-004: Access auditing as a reusable building block

## Status

Accepted. Implemented in Medical Appointments; the other services have not adopted it yet.

## Context

ADR-003 lets health workers and administrators see every patient's appointments, which is personal health data, and records as a known gap that nothing says who looked at what. The security guidelines ask that access to sensitive data and administrative actions be traceable. The project owner asked for a reusable implementation rather than something specific to one service.

Constraints: each service owns its database (no shared audit database), the services already use MediatR pipeline behaviors for cross-cutting rules, and the audit trail itself must not be easy to alter or skip.

## Decision

- A building block with two projects: `Auditing` (contracts: `AuditEntry`, `IAuditLog`, `IAuditReader`, `IAuditedRequest`, and an `AuditBehavior` for MediatR) and `Auditing.Infrastructure` (EF Core store, model configuration, DI registration, a PostgreSQL trigger that rejects `UPDATE`/`DELETE`). Each service stores its entries in **its own database**.
- **Declarative by default:** a command or query that implements `IAuditedRequest` is recorded by the outermost pipeline behavior with its outcome (`Success`, `Failure`, `Denied`), so denied accesses and validation failures are recorded too. Cases that depend on the data (an administrator reading someone else's appointment) call `IAuditLog` from the handler.
- Authorization-policy denials (`403` for an authenticated user) are recorded by a decorator of the authorization result handler, for the whole API without touching controllers.
- **Fail closed:** if the entry cannot be written, the exception propagates and the operation fails.
- The log is append-only at the database level and is readable only by administrators. Reading the log is itself audited.
- Entries contain identifiers and filters, never personal data, passwords or tokens.

## Alternatives Considered

- **Log lines only (Serilog).** Already exist, but are not queryable by an administrator, are rotated away and have no integrity guarantee. They remain the place for `traceId` correlation.
- **EF `SaveChanges` interceptor that records every entity change.** Captures data changes without marking anything, but records changes, not reads (the main risk here), and it would store entity values, which are personal data.
- **A central audit service fed by events.** Better integrity and one place to query, but needs an outbox to be reliable (the bus is best-effort, ADR-002), and the lost-event case is unacceptable for an audit trail. Remains the way to go to an external write-only store.
- **Attributes on controller actions.** Misses handlers called from elsewhere and cannot see the result of the operation.

## Consequences

- Operations of a topic are audited by adding one marker interface; a new service adopts the block in a handful of steps ([docs/AUDITING.md](../../AUDITING.md)).
- The audit write is not in the same transaction as the operation: the operation can succeed and the API still fail if the write fails. Accepted until there is an outbox.
- The trigger stops application-level tampering, not the database owner. A write-only external sink is the next level and is not built.
- The table grows without bound; retention is undecided.
- Every audited request adds one insert (and a read of the audit table for the audit query itself): negligible at this scale, to be revisited under load.
- Identity (`GET /auth/{id}`) and Notifications are not covered yet.

## References

- [docs/AUDITING.md](../../AUDITING.md)
- ADR-003 (admin areas and roles), ADR-002 (event bus: why not events)
