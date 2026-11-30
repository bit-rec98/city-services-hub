# AGENTS.md

Guidance for AI coding agents working in this repository. Humans can use it too. It is a pointer to the project's real sources, not a replacement for them: when this file and the code disagree, the code wins, so fix this file.

## What this is

Microservices platform for municipal services: .NET 8 services (Identity, Medical Appointments, Notifications) behind a YARP gateway, plus a React frontend. Documentation is written in Spanish; keep that language when editing `README.md`, `SUMMARY.md` and `docs/`. Code identifiers are in English; user-facing messages and comments are mostly Spanish. Commit messages use Conventional Commits in English (`fix(scope): ...`, `feat(...)`, `docs: ...`).

Start with `README.md`, then `SUMMARY.md` (verified status and known limitations) and `docs/architecture/decisions/` (ADRs). Treat documentation as context, not proof: verify against the code.

## Standards

Work follows the shared engineering standards (coding, security, documentation). Their location is machine-specific, so ask the user for the path if you cannot find them. Read the quick reference first, and the full section for any risky area (authentication, authorization, data access, infrastructure). MUST-level rules are violations; SHOULD-level gaps are suggestions.

Rules that matter most here:

- Never commit secrets. They come from environment variables (`.env`, git-ignored; template in `.env.example` with placeholders only).
- Authorization is enforced on the server, per resource. User identity comes from the validated token via `ICurrentUserService`, never from request bodies or routes.
- Validate external input at the boundary. Do not weaken or disable authentication, authorization, validation or security middleware to make a test pass.
- Do not claim something works without running it. Report what was verified and what was not.
- Keep changes scoped; no unrelated refactors. Update the affected docs in the same change.
- Ask before: pushing, opening or merging PRs, deleting branches, or starting the optional suggestions in `SUMMARY.md`.

## Commands

```bash
dotnet build CityServicesHub.sln
dotnet test CityServicesHub.sln --filter "Category!=Integration"   # unit tests: fast, no Docker
dotnet test CityServicesHub.sln --filter "Category=Integration"    # integration tests: real APIs on Postgres/Redis via Testcontainers (needs Docker;
                                                                   # TEST_POSTGRES_IMAGE / TEST_REDIS_IMAGE override postgres:15-alpine / redis:7-alpine)
dotnet tool restore                              # installs the pinned dotnet-ef (.config/dotnet-tools.json)

cd src/WebApp && npm ci && npm run lint && npm test && npm run build   # component tests (Vitest) mock the HTTP services; there are no browser tests

docker compose up -d --build && ./scripts/smoke-test.sh      # whole stack (needs a .env, see .env.example) + end-to-end smoke test; docker compose down -v when done
```

Services need configuration to run; see "Configuración" in `README.md`. At minimum `JwtSettings__SecretKey` (32+ bytes; a service refuses to start without it) and the service's `ConnectionStrings__...Db`.

Migrations (always pass the context; Medical Appointments also contains an unused duplicate `AppointmentsDbContext`):

```bash
dotnet tool run dotnet-ef migrations add <Name> \
  --project src/Services/<Service>/<Service>.Infrastructure --context <Service>DbContext --output-dir Migrations
```

## Layout and conventions

- `src/Services/<Service>/` is split into `.Domain`, `.Application` (MediatR commands/queries, validators, access rules), `.Infrastructure` (EF Core, repositories) and `.API` (thin controllers), plus `.Tests` (unit; xUnit, FluentAssertions, Moq) and, for Identity and Medical Appointments, `.IntegrationTests` (`WebApplicationFactory` + Testcontainers; Postgres, plus Redis where events are involved). Mocks hid several real bugs here (jsonb, EF keys, validators), so add or extend an integration test when changing persistence, validation or authorization behavior.
- Business and access rules live in `Application`/`Domain`, not in controllers. Handlers return `Result`/`Result<T>`; controllers map error codes to HTTP statuses.
- Shared building blocks are in `src/BuildingBlocks` (`Common`, `Logging`, `Security`, `EventBus`). Services talk asynchronously only through the Redis Streams bus (`IEventBus`, `AddEventHandler`, `AddRedisStreamEventConsumer`); read `docs/EVENTS.md` before adding an event or a consumer, and keep handlers idempotent (delivery is at-least-once). JWT validation and CORS are registered only through `AddCityServicesJwtAuthentication` and `AddCityServicesCors`; do not reimplement them per service.
- Each service owns its PostgreSQL database and role. Do not connect as the superuser or share databases across services.
- `src/ApiGateway/ApiGateway/` (Ocelot) and `src/Shared/Common` are leftovers outside the solution (`Shared/Common` is only used by Medical Appointments' generic repository).

## Pitfalls already hit in this codebase

- **jsonb collections:** Npgsql 8 needs `EnableDynamicJson()` on the data source to read `List<T>`/`Dictionary` columns. It is configured in each `DependencyInjection.cs`; keep it when changing DB setup.
- **Client-assigned Guid keys:** EF treats a new child entity with a preset key as existing and emits an UPDATE. Declare `ValueGeneratedNever()` for such keys and avoid calling `Update()` on an already-tracked aggregate.
- **`IsInEnum()`** only works on enum-typed properties; for an `int` property it rejects every value.
- **Calendar dates:** `Appointment.ScheduledDate` is a PostgreSQL `date`; do not store it as `timestamptz`.
- **Validation in Medical Appointments** runs through a MediatR behavior that returns a failed `Result` (`Validation.Failed`), not an exception.
- Environment variable names containing `-` (YARP cluster overrides) cannot be `export`ed in bash; use `env "NAME=value" command`. Do not use `pkill -f` with a service name: it can match your own shell command.
- **Docker build context:** the .NET images use the repository root as context, so `.dockerignore` must keep `.env`, `.git` and `bin/obj` out; do not remove those entries. The frontend image is built with `VITE_API_URL=/api/v1` (Nginx proxies `/api` to the gateway).
- **Demo data:** `Seed__DemoData=true` (set in the compose file) loads fixed-ID health centers and doctors; the smoke test and the docs rely on those ids (`DemoDataSeeder.cs`). There is no admin API for them yet.
- **List columns (jsonb):** EF compares `List<T>` columns by reference unless they have a content `ValueComparer`; without it, adding or removing an element of a loaded list is not saved (the repositories do not call `Update()` on tracked aggregates). Keep `ListComparer` on `Specialties`, `SecondarySpecialties`, `HealthCenterIds` and Identity `Roles`.
- **Booking time:** reservation rules use `BookingClock` (local time of `Booking:TimeZoneId`), not `DateTime.Now`. The integration fixture swaps `TimeProvider` for an offset clock (`AdvanceClock`) to test "complete" and "no-show". The domain only keeps a coarse one-day past-date guard.
- **Admin areas and roles:** admin endpoints live under `/api/v1/admin/<topic>/...` with a policy per topic, and requests carry `IAdministratorRequest` / `IStaffRequest` so the MediatR `AuthorizationBehavior` checks roles again. Read `docs/ADMIN.md` before adding one. Error codes map to HTTP in `ApiResultExtensions` (`*.NotFound` is 404).
- **Auditing:** operations on someone else's data, admin operations and denied access go to an append-only table (`BuildingBlocks/Auditing`; read `docs/AUDITING.md` before adding an audited operation or a service). Mark requests with `IAuditedRequest`; never put personal data or secrets in `AuditDetails`. `AddAuditBehavior()` must be registered before the other pipeline behaviors, and a new service's Dockerfile needs the two `COPY` lines of the building block's `.csproj` files. The trigger that blocks `UPDATE`/`DELETE` is added by hand in the migration (`AddAppendOnlyAuditTrigger`).
- **Gateway login limiter:** `/auth/login` is limited to 5 per minute per IP; the smoke test retries after a 429.
- **Staff accounts:** `admin.demo@example.com` / `staff.demo@example.com` exist only with `Seed__DemoData=true` and `DEMO_USERS_PASSWORD` set in `.env`; never write that password anywhere in the repository.
- Docker Compose interpolation fails closed on missing `.env` values; that is intended. Redis has a password (`REDIS_PASSWORD`), so connection strings need `,password=...`.
- **Event handlers:** the consumer invokes them in a new DI scope per message and retries on any exception; an exception that never succeeds ends in `events:<topic>:dead`. Do not swallow errors in a handler if you want the retry.

## Known gaps to keep in mind

Events have no outbox (an event can be lost if Redis fails exactly when publishing), dead-lettered events are not reprocessed, and only the appointment events exist. 2FA is not implemented (login for users with 2FA enabled is always rejected). The frontend does not use the doctors, slots, reschedule, notifications or admin endpoints yet, and still calls `/auth/refresh`, which does not exist. There is no API to assign roles. The full list is in `SUMMARY.md`.
