# Hub de Servicios Ciudadanos

Plataforma web para centralizar servicios municipales/provinciales, inspirada en plataformas como Ciudadano Digital de Córdoba (Argentina). Se construye con microservicios en .NET 8 y un frontend en React.

> **Estado: en desarrollo temprano.** Hoy existen el servicio de identidad, el de turnos médicos y el de notificaciones, el gateway y un frontend básico. Los demás módulos son solo planes. Ver [Estado de implementación](SUMMARY.md) para el detalle y las limitaciones conocidas.

## Funcionalidades

**Implementadas (con limitaciones, ver [SUMMARY.md](SUMMARY.md)):**

- Registro e inicio de sesión de usuarios con JWT (Identity).
- Turnos médicos (Medical Appointments): listar médicos y **franjas libres**, reservar, consultar, listar, confirmar, **reprogramar** y cancelar. El servidor aplica las reglas de reserva (horario de atención del médico, franjas, sin superposiciones, a futuro y hasta 90 días) y el acceso se limita al paciente titular y a administradores.
- **Administración de turnos** (`/api/v1/admin/appointments`): centros de salud, médicos, asignaciones, especialidades y horarios (administradores); búsqueda de turnos, completar atención y marcar ausencias (personal de salud y administradores). Roles y alcance por tema: [docs/ADMIN.md](docs/ADMIN.md).
- **Auditoría de accesos**: las operaciones de administración, la lectura de turnos ajenos y los accesos denegados quedan en un registro de solo agregar que consultan los administradores; es un bloque reutilizable ([docs/AUDITING.md](docs/AUDITING.md)).
- Notificaciones por usuario: listar, contar no leídas, marcar como leídas (Notifications). Se crean solas cuando se agenda, confirma o cancela un turno, mediante eventos por Redis Streams ([docs/EVENTS.md](docs/EVENTS.md)). El envío por canales externos (email, SMS, push) es un stub.
- API Gateway con YARP: enrutamiento, rate limiting y CORS.
- Frontend: inicio de sesión, registro, panel con los próximos turnos y la actividad real, **reserva de turnos** (especialidad, centro, médico, día y franja libre), detalle del turno con confirmar, reprogramar y cancelar, y **notificaciones** con contador. Todavía no tiene pantallas de administración ni de auditoría (ver [SUMMARY.md](SUMMARY.md)).

**Planificadas (no existe código):** Legislative, Human Resources, Tax Management, Document Management y Citizen Portal. Recuperación de contraseña, refresco de tokens, verificación de 2FA y una API para asignar roles a los usuarios tampoco están disponibles. La administración de los demás temas (impuestos, RR. HH., legislativo) y de Identidad está solo propuesta ([docs/ADMIN.md](docs/ADMIN.md)).

## Stack tecnológico

| Capa | Tecnologías |
|---|---|
| Backend | .NET 8, ASP.NET Core Web API, Entity Framework Core 8 (Npgsql), MediatR, FluentValidation, Serilog, BCrypt.Net, YARP, AspNetCoreRateLimit |
| Frontend | React 19, TypeScript, Vite (`rolldown-vite`), Tailwind CSS 4, Zustand, TanStack Query, React Router 7, Axios, React Hook Form + Zod |
| Infraestructura | PostgreSQL, Redis, Docker Compose, Nginx (frontend) |

Redis cumple dos funciones: caché distribuida y bus de eventos entre servicios (Redis Streams, [ADR-002](docs/architecture/decisions/ADR-002-event-bus.md)). No hay otro broker.

## Arquitectura

Cada microservicio sigue Clean Architecture (`API → Application → Domain`, con `Infrastructure` implementando las interfaces) y CQRS con MediatR. Cada servicio tiene su propia base de datos PostgreSQL.

```
Frontend (React) ──► API Gateway (YARP) ──► Identity API
                                       ├──► Medical Appointments API
                                       └──► Notifications API
        Medical Appointments ──(eventos: Redis Streams)──► Notifications
                         PostgreSQL (una base por servicio) · Redis (caché y eventos)
```

La validación de JWT, la política de CORS y la identidad del usuario actual están centralizadas en `src/BuildingBlocks/Security`. Más detalle en [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md).

## Requisitos previos

- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)
- [Node.js 20+](https://nodejs.org/) (el Dockerfile y CI usan Node 20)
- [Docker](https://www.docker.com/) con Docker Compose v2

## Configuración

Los secretos **no** están en el repositorio. Se leen de variables de entorno.

1. Copiar la plantilla y completar cada valor (el archivo `.env` está en `.gitignore`):

   ```bash
   cp .env.example .env
   ```

   Generar valores fuertes, por ejemplo con `openssl rand -base64 48`.

2. Variables de entorno:

   | Variable | Obligatoria | Descripción |
   |---|---|---|
   | `POSTGRES_ADMIN_USER` | No (por defecto `postgres`) | Cuenta administradora de PostgreSQL, usada solo para inicializar las bases. |
   | `POSTGRES_ADMIN_PASSWORD` | Sí | Contraseña de esa cuenta. |
   | `IDENTITY_DB_PASSWORD` | Sí | Contraseña del rol `identity_user` (dueño de `identity_db`). |
   | `APPOINTMENTS_DB_PASSWORD` | Sí | Contraseña del rol `appointments_user` (dueño de `medical_appointments_db`). |
   | `NOTIFICATIONS_DB_PASSWORD` | Sí | Contraseña del rol `notifications_user` (dueño de `notifications_db`). |
   | `JWT_SECRET_KEY` | Sí | Clave HMAC (HS256) compartida por todos los servicios, de al menos 32 bytes. |
   | `DEMO_USERS_PASSWORD` | Sí (en el compose) | Contraseña de las cuentas de demostración `admin.demo@example.com` (rol `Administrator`) y `staff.demo@example.com` (`HealthWorker`). Úsala solo en demos; debe ser robusta. |
   | `REDIS_PASSWORD` | Sí | Contraseña de Redis (`requirepass`); los servicios la reciben dentro de `ConnectionStrings__Redis`. |

   Los servicios se configuran con estas claves de .NET (en Docker Compose las rellena el compose a partir del `.env`):

   | Clave | Servicios | Descripción |
   |---|---|---|
   | `JwtSettings__SecretKey` | Todos | Clave de firma. Sin ella el servicio **no arranca**. |
   | `JwtSettings__Issuer`, `JwtSettings__Audience` | Todos | Ya definidos en `appsettings.json` (`CityServicesHub`). |
   | `ConnectionStrings__IdentityDb` | Identity | Cadena de conexión a PostgreSQL. |
   | `ConnectionStrings__MedicalAppointmentsDb` | Medical Appointments | Cadena de conexión a PostgreSQL. |
   | `ConnectionStrings__NotificationsDb` | Notifications | Cadena de conexión a PostgreSQL. |
   | `ConnectionStrings__Redis` | Identity, Medical Appointments, Notifications | Conexión a Redis, p. ej. `redis:6379,password=<REDIS_PASSWORD>` (por defecto `localhost:6379`, sin contraseña). |
   | `EventBus__*` | Medical Appointments, Notifications | Ajustes del bus de eventos (reintentos, tiempos, tamaño); ver [docs/EVENTS.md](docs/EVENTS.md#7-configuración). |
   | `Seed__DemoData` | Identity, Medical Appointments | `true` carga datos de demostración: centros, médicos y horarios (Appointments) y las dos cuentas de personal (Identity). Solo demo/desarrollo; el compose lo activa. |
   | `Seed__DemoUsersPassword` | Identity | Contraseña de las cuentas de demostración; el compose la toma de `DEMO_USERS_PASSWORD`. Sin ella no se crean. |
   | `Booking__TimeZoneId` | Medical Appointments | Zona horaria de los turnos (fecha y hora locales del centro). Por defecto `America/Argentina/Cordoba`; si no existe en el sistema usa UTC. |
   | `Database__MigrateOnStartup` | Identity, Medical Appointments, Notifications | `true` aplica las migraciones al arrancar (el compose lo activa). |
   | `Cors__AllowedOrigins__0`, `__1`, … | Identity, Medical Appointments | Orígenes permitidos (por defecto `http://localhost:3000` y `http://localhost:5173`). Sin orígenes no se permite ninguno; `*` se rechaza. |
   | `SendGrid__ApiKey` | Notifications | Opcional. Sin ella los emails se marcan como fallidos (no se envían); las notificaciones in-app no dependen de ella. El envío real sigue siendo un stub. |

   El frontend usa `VITE_API_URL` (por defecto `http://localhost:5000/api/v1`, el gateway).

## Ejecución

### Con Docker Compose

```bash
docker compose up -d --build
```

| Componente | URL / puerto |
|---|---|
| Frontend (Nginx) | http://localhost:3000 |
| API Gateway | http://localhost:5000 |
| Identity API | http://localhost:5001 (Swagger en `/swagger`) |
| Medical Appointments API | http://localhost:5002 (Swagger en `/swagger`) |
| Notifications API | http://localhost:5003 (Swagger en `/swagger`) |
| PostgreSQL / Redis | 5432 / 6379 |

El frontend usa la URL relativa `/api/v1`: su Nginx reenvía `/api` al gateway, así que el navegador solo necesita el puerto 3000.

Qué hace el compose: los tres servicios aplican sus migraciones al arrancar (`Database__MigrateOnStartup=true`), Medical Appointments carga **datos de demostración** (`Seed__DemoData=true`: 2 centros de salud, 4 médicos con sus horarios, ver [docs/DEVELOPMENT.md](docs/DEVELOPMENT.md#datos-de-demostración)) e Identity crea las cuentas de personal de demostración, el gateway apunta a los servicios por su nombre y Redis exige contraseña. Es un entorno de demostración/desarrollo (`ASPNETCORE_ENVIRONMENT=Development`), no de producción.

**Comprobar que todo funciona:**

```bash
./scripts/smoke-test.sh     # requiere curl y jq; el stack debe estar levantado
```

Recorre el flujo principal (registro, login, médicos y franjas, reserva, reprogramación, administración con las cuentas de demostración y las notificaciones que llegan por eventos) y falla con código distinto de cero si algo no responde. CI lo ejecuta en cada pull request. Estado de verificación en [SUMMARY.md](SUMMARY.md).

### Desarrollo local (sin Docker para los servicios)

1. Levantar la infraestructura (requiere el `.env` del paso anterior):

   ```bash
   docker compose up -d postgres redis
   ```

   Redis exige `REDIS_PASSWORD`: los servicios que lo usan necesitan `export ConnectionStrings__Redis="localhost:6379,password=<REDIS_PASSWORD>"`.

2. Exportar la configuración del servicio y ejecutarlo. Ejemplo para Identity (los puertos 5001/5002/5003 son los que espera la configuración del gateway):

   ```bash
   export JwtSettings__SecretKey="<el mismo valor de JWT_SECRET_KEY>"
   export ConnectionStrings__IdentityDb="Host=localhost;Port=5432;Database=identity_db;Username=identity_user;Password=<IDENTITY_DB_PASSWORD>"
   export Database__MigrateOnStartup=true   # aplica las migraciones al arrancar (opcional; ver docs/DEVELOPMENT.md)
   ASPNETCORE_URLS=http://localhost:5001 dotnet run --project src/Services/Identity/Identity.API
   ```

   Medical Appointments se ejecuta igual con `ConnectionStrings__MedicalAppointmentsDb` y puerto 5002; Notifications, con `ConnectionStrings__NotificationsDb` y puerto 5003. El gateway (`src/ApiGateway`) usa el puerto 5000 y también requiere `JwtSettings__SecretKey`.

3. Frontend:

   ```bash
   cd src/WebApp
   npm ci
   npm run dev      # http://localhost:5173
   ```

## Pruebas

```bash
dotnet test CityServicesHub.sln --filter "Category!=Integration"   # unitarias, sin Docker
dotnet test CityServicesHub.sln --filter "Category=Integration"    # integración con PostgreSQL en Docker (Testcontainers)
cd src/WebApp && npm run lint && npm test && npm run build   # pruebas de componentes (API simulada)
```

Las pruebas de integración levantan las APIs reales contra un PostgreSQL y un Redis desechables (necesitan Docker; ver [docs/DEVELOPMENT.md](docs/DEVELOPMENT.md#pruebas)). CI (`.github/workflows/ci.yml`) compila el backend y ejecuta ambos grupos de pruebas, y hace lint y build del frontend en push y pull request a `main` y `development`.

## Estructura del proyecto

```
src/
├── ApiGateway/              # Gateway YARP (el subdirectorio ApiGateway/ApiGateway es una copia Ocelot sin uso)
├── BuildingBlocks/          # Código compartido: Common, EventBus (Redis Streams), Logging, Security (+ pruebas)
├── Services/
│   ├── Identity/            # Registro, login, JWT
│   ├── MedicalAppointments/ # Turnos médicos y centros de salud
│   └── Notifications/       # Notificaciones de usuario
├── Shared/Common/           # Tipos que duplican a BuildingBlocks/Common; solo los usa el repositorio genérico de Medical Appointments; fuera de la solución
└── WebApp/                  # Frontend React
docs/                        # Arquitectura, API, eventos y guía de desarrollo
scripts/                     # Inicialización de PostgreSQL
```

## Documentación

- [Estado de implementación y limitaciones](SUMMARY.md)
- [Arquitectura](docs/ARCHITECTURE.md)
- [API](docs/API.md)
- [Guía de desarrollo](docs/DEVELOPMENT.md)
- [Administración por tema: roles y alcance](docs/ADMIN.md)
- [Auditoría de accesos](docs/AUDITING.md)
- [Eventos entre servicios (Redis Streams)](docs/EVENTS.md)
- [Decisiones de arquitectura (ADR)](docs/architecture/decisions/)
- [AGENTS.md](AGENTS.md): guía para agentes de IA y contribuyentes sobre comandos, convenciones y errores ya encontrados

## Licencia

No hay un archivo `LICENSE` en el repositorio; la licencia está pendiente de definir.
