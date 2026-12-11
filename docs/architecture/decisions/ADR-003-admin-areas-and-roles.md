# ADR-003: Administration areas per topic and role-based policies

## Status

Accepted. Direction given by the project owner ("define the admin scope for each topic: economy, management, appointments, and so on"); implemented for the appointments topic. The admin scopes of the other topics are **not** decided: see [docs/ADMIN.md](../../ADMIN.md) for the proposal.

## Context

The system will have several topics (appointments, taxes, human resources, legislative, identity), each with staff who administer its data. Until now there was no administration at all: the only way to create health centers or doctors was to seed them, and a user could only be given a role by editing the database.

Identity already defines a role enum (`Citizen`, `HealthWorker`, `TaxAgent`, `HRManager`, `LegislativeStaff`, `Administrator`, `SuperAdmin`, …) and puts the roles in the JWT, which every service validates with the same contract (ADR-001).

## Decision

- Each topic has its own **administration area** at `/api/v1/admin/<topic>/...`, served by the service that owns the topic and routed by the gateway.
- Access to an area is decided by **role-based authorization policies** defined in the owning service (for appointments: `AppointmentsAdmin` = `Administrator`/`SuperAdmin`; `AppointmentsStaff` = those plus `HealthWorker`). What the citizen does with their own data stays on the normal routes and is authorized by **ownership of the resource**, not by role.
- Roles are checked twice: by the API policy and by a MediatR authorization behavior in the application layer, driven by marker interfaces on the requests (`IAdministratorRequest`, `IStaffRequest`). A handler invoked from anywhere else is still protected, and a missing role never turns into a permissive default.
- Operations that would leave orphaned or inconsistent data are rejected with a conflict until the cause is resolved (for example removing a doctor from a center that has upcoming appointments).
- The demo seed creates an administrator and a health worker; their password comes from configuration (`DEMO_USERS_PASSWORD`), never from the code.

## Alternatives Considered

- **One generic admin service for every topic.** Central place for roles, but it would need to know every topic's data and rules, and would couple them. Rejected: each topic owns its data and its rules.
- **Roles and permissions managed as data (RBAC tables, permission claims).** More flexible, but needs a permission model, a way to assign them and an admin UI; too much for the MVP. The enum roles are enough while there are few topics. It remains the way forward if finer-grained permissions are needed.
- **Authorize only in the controllers.** Simplest, but a handler reused from another entry point (a consumer, a job) would be unprotected. Rejected in favor of checking in both places.
- **Admin endpoints mixed with the public ones** (for example `POST /doctors`). Rejected: the access rule would differ endpoint by endpoint, and the public API would carry operations that citizens must never see.

## Consequences

- A clear convention for new topics (route, policy, markers, tests, docs): see [docs/ADMIN.md](../../ADMIN.md#5-cómo-agregar-el-área-de-administración-de-un-tema).
- The role of a user is only as fresh as its token: a role granted or revoked applies when the token is renewed (up to `JwtSettings:ExpirationMinutes`). There is no revocation (see ADR-001).
- There is **no API to assign roles yet**; accounts with staff roles come from the demo seed or from the database. The Identity administration area is the first one to build.
- `HealthWorker` has access to every patient's appointments through the staff search, which is personal health data: it is allowed on purpose (they attend the patients) and is audited since ADR-004 (who looked at what, with outcome), but the access itself is still granted to every health worker.
- `Administrator` and `SuperAdmin` have the same permissions today; `SuperAdmin` exists for future differentiation.

## References

- [docs/ADMIN.md](../../ADMIN.md)
- `src/Services/MedicalAppointments/MedicalAppointments.API/AppointmentsPolicies.cs`
- `src/Services/MedicalAppointments/MedicalAppointments.Application/Behaviors/AuthorizationBehavior.cs`
- ADR-001 (JWT), security guidelines §7 (authorization and access control)
