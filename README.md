# ZabanLab API

Open-source research platform for Persian NLP: text classification, hate speech detection,
toxicity detection and AI model evaluation.

This repository contains the **ASP.NET Core backend foundation** only. The frontend and the
Python FastAPI inference service are separate, independent projects.

- .NET 10 (LTS), ASP.NET Core minimal APIs
- Clean Architecture + DDD + modular monolith
- Entity Framework Core 10 + PostgreSQL
- ASP.NET Core Identity + JWT access tokens + rotating refresh tokens
- Research project management with resource-level authorization
- User management for administrators
- OpenAPI, Swagger UI, API versioning, health checks, rate limiting, structured logging
- xUnit unit tests and PostgreSQL integration tests

## Repository layout

```
ZabanLab/
├── apps/
│   └── api/
│       ├── ZabanLab.Api/            # composition root, HTTP endpoints, middleware
│       └── ZabanLab.sln             # solution file
├── src/
│   ├── ZabanLab.Domain/             # entities, value rules, enums, domain exceptions
│   ├── ZabanLab.Application/        # use cases, CQRS, DTOs, validation, abstractions
│   ├── ZabanLab.Infrastructure/     # EF Core, Identity, JWT, AI client, cache, migrations
│   └── ZabanLab.Shared/             # Result types, error and response contracts
├── tests/
│   ├── ZabanLab.UnitTests/
│   └── ZabanLab.IntegrationTests/   # EF InMemory for probes, real PostgreSQL for features
├── docs/
│   ├── architecture/
│   ├── development.md
│   └── environment-variables.md
├── docker-compose.yml               # PostgreSQL + Redis + API
├── .env.example
└── Directory.Packages.props         # central package versions
```

Dependency direction: `Domain <- Application <- Infrastructure <- Api`.
`Shared` is used by every layer and depends on nothing.

Details: [docs/architecture/overview.md](docs/architecture/overview.md) and
[docs/architecture/project-structure.md](docs/architecture/project-structure.md).

## Requirements

- .NET 10 SDK (10.0.4xx)
- PostgreSQL 17 or later (local or Docker); tested with 19. Needed for the API and for the
  PostgreSQL integration tests
- Optional: Redis 7
- Optional: `dotnet-ef` 10 for migrations

On this machine the SDK is installed for the current user at `C:\Users\arash\.dotnet10`
and `dotnet-ef` 10.0.16 is installed at `C:\Users\arash\.dotnet\tools`.

## Quick start (PowerShell)

```powershell
$env:PATH = "C:\Users\arash\.dotnet10;C:\Users\arash\.dotnet\tools;$env:PATH"
$env:DOTNET_ROOT = "C:\Users\arash\.dotnet10"

cd D:\Projects\ZabanLab
dotnet restore apps/api/ZabanLab.sln
dotnet build apps/api/ZabanLab.sln
dotnet test apps/api/ZabanLab.sln
```

Set the connection string as a user secret (never in a tracked file):

```powershell
cd D:\Projects\ZabanLab
dotnet user-secrets set "ConnectionStrings:Default" "Host=localhost;Port=5432;Database=zabanlab_dev;Username=zabanlab;Password=YOUR_PASSWORD" --project apps/api/ZabanLab.Api
dotnet user-secrets set "ConnectionStrings:Tests"   "Host=localhost;Port=5432;Database=zabanlab_tests;Username=zabanlab;Password=YOUR_PASSWORD" --project apps/api/ZabanLab.Api
dotnet user-secrets set "Jwt:SigningKey" "a_random_value_with_at_least_32_characters" --project apps/api/ZabanLab.Api
```

Then:

```powershell
dotnet run --project apps/api/ZabanLab.Api
```

The API listens on `http://localhost:5080` by default (see `Properties/launchSettings.json`).

## Endpoints

All public routes live under `/api/v1`.

| Method | Path                              | Auth                | Purpose                                      |
|--------|-----------------------------------|---------------------|----------------------------------------------|
| GET    | `/api/v1/health`                  | none                | Liveness. No database access.                |
| GET    | `/api/v1/health/ready`            | none                | Readiness with a PostgreSQL probe.           |
| GET    | `/api/v1/system/info`             | none                | Runtime information, no secrets.             |
| POST   | `/api/v1/auth/register`           | none, rate limited  | Public registration, always role `Researcher`.|
| POST   | `/api/v1/auth/login`              | none, rate limited  | Access token plus refresh token.             |
| POST   | `/api/v1/auth/refresh`            | none, rate limited  | Rotates the refresh token.                   |
| POST   | `/api/v1/auth/logout`             | bearer              | Revokes the refresh token of the session.    |
| GET    | `/api/v1/auth/me`                 | bearer              | Profile of the caller.                       |
| GET    | `/api/v1/users/me`                | bearer              | Same profile through the user resource.      |
| PUT    | `/api/v1/users/me`                | bearer              | Updates the display name.                    |
| GET    | `/api/v1/users`                   | `Administrator`     | Paged user list.                             |
| GET    | `/api/v1/users/{id}`              | `Administrator` or self | One user account.                         |
| POST   | `/api/v1/users/{id}/activate`     | `Administrator`     | Reactivates an account.                      |
| POST   | `/api/v1/users/{id}/deactivate`   | `Administrator`     | Deactivates an account and revokes sessions. |
| PUT    | `/api/v1/users/{id}/roles`        | `Administrator`     | Replaces the roles of an account.            |
| POST   | `/api/v1/projects`                | `Researcher` or `Administrator` | Creates a project.              |
| GET    | `/api/v1/projects`                | bearer              | Paged, filtered, searchable project list.    |
| GET    | `/api/v1/projects/{id}`           | bearer + ownership  | One project.                                 |
| PUT    | `/api/v1/projects/{id}`           | bearer + ownership  | Replaces project content and status.         |
| DELETE | `/api/v1/projects/{id}`           | bearer + ownership  | Deletes a project.                           |
| GET    | `/swagger`                        | none                | Swagger UI. Enabled in Development by default.|
| GET    | `/swagger/v1/swagger.json`        | none                | OpenAPI document used by Swagger UI.         |
| GET    | `/openapi/v1.json`                | none                | OpenAPI 3.1 document with the `Bearer` scheme.|

Conventions, error contract and OpenAPI instructions: [docs/architecture/api.md](docs/architecture/api.md).

## Authentication

1. `POST /api/v1/auth/register` with `email`, `password` and `displayName`.
   The account receives the `Researcher` role. Public registration cannot grant
   `Administrator` or `Reviewer`.
2. `POST /api/v1/auth/login` with `email` and `password`. The response contains `accessToken`
   (JWT, 60 minutes), `refreshToken` (14 days) and the public profile.
3. Send the access token: `Authorization: Bearer <accessToken>`.
4. `POST /api/v1/auth/refresh` with `refreshToken`. The old token is revoked and a new pair is
   returned. Presenting a revoked token again revokes every session of that user.
5. `POST /api/v1/auth/logout` with `refreshToken` revokes that token when it belongs to the caller.

Only a SHA-256 hash of a refresh token is stored. Passwords are hashed by ASP.NET Core
Identity. Five wrong passwords lock the account for 15 minutes. Every login failure returns
the same `401` message, so a caller cannot test whether an email address exists.

## First administrator

There is no default account and no default password. Create the first administrator like this:

```powershell
# 1. Register the account through the public endpoint (any password that follows the policy)
$body = @{ email = "admin@example.org"; password = "Str0ng!Password123"; displayName = "First admin" } | ConvertTo-Json
Invoke-RestMethod -Method Post -Uri "http://localhost:5080/api/v1/auth/register" -ContentType "application/json" -Body $body

# 2. Promote that existing account; the API exits after the promotion
dotnet run --project apps/api/ZabanLab.Api -- --promote-admin admin@example.org

# 3. Log in again to receive a token that carries the Administrator role
```

The command only promotes an account that already exists. It never creates a user and never
sets a password.

## Database

PostgreSQL with EF Core. Migrations:

| Migration                              | Content                                                     |
|----------------------------------------|-------------------------------------------------------------|
| `20261214221718_InitialCreate`         | Identity tables, projects, analysis, models, keys, evaluation |
| `20261214224356_AddAuthenticationAndProjectDetails` | `refresh_tokens`, `users.IsActive`, project objectives and methodology |

```powershell
# apply the migrations (safe to repeat)
$env:ConnectionStrings__Default = "Host=localhost;Port=5432;Database=zabanlab_dev;Username=zabanlab;Password=YOUR_PASSWORD"
dotnet ef database update --project src/ZabanLab.Infrastructure --startup-project apps/api/ZabanLab.Api
```

Startup migration and role seeding are **off** by default, so the API starts without a
database. Turn them on with `Database__MigrateOnStartup=true` and
`Database__SeedRolesOnStartup=true` (the container setup does this).

Roles only: `Administrator`, `Researcher`, `Reviewer`. No user is seeded.

Details: [docs/architecture/database.md](docs/architecture/database.md).

## Security

- ASP.NET Core Identity with its standard password hasher and policy (12+ characters,
  upper case, lower case, digit, symbol).
- JWT bearer authentication with HMAC-SHA256 and validated issuer, audience and lifetime.
- Rotating refresh tokens, stored as SHA-256 hashes, with reuse detection and revocation.
- Role policies `AdministratorOnly` and `ResearcherOnly`, plus resource-level ownership checks
  for every project operation.
- Rate limits: 120 requests per minute per address, and 10 per minute for login, register and
  refresh.
- Secrets from environment variables or user secrets. No credential is stored in a tracked file.
- Global exception handler, correlation IDs and one JSON error contract, also for `401` and `403`.

Details: [docs/architecture/security.md](docs/architecture/security.md).

## Docker

`docker-compose.yml` starts PostgreSQL, Redis and the API, and applies migrations on start.

```powershell
Copy-Item .env.example .env     # then change the passwords and signing key
docker compose up --build
```

## Documentation

- [Architecture overview](docs/architecture/overview.md)
- [Project structure](docs/architecture/project-structure.md)
- [Database and migrations](docs/architecture/database.md)
- [Security](docs/architecture/security.md)
- [API conventions](docs/architecture/api.md)
- [Architecture decisions](docs/architecture/decisions.md)
- [Local development](docs/development.md)
- [Environment variables](docs/environment-variables.md)

## Verified state

Checked on 2026-12-14 with SDK 10.0.405 and PostgreSQL 19.0:

- `dotnet build apps/api/ZabanLab.sln` - succeeded, 0 warnings, 0 errors.
- `dotnet test apps/api/ZabanLab.sln` - 129 passed (81 unit, 48 integration), 0 failed.
  The integration tests use a real PostgreSQL database (`zabanlab_tests`) with the real
  registration, including its retrying execution strategy.
- `dotnet ef database update` - migration `20261214224356_AddAuthenticationAndProjectDetails`
  applied to `zabanlab_dev`. `dotnet ef migrations has-pending-model-changes` reports no changes.
- Real HTTP checks with the API on `http://127.0.0.1:5080` (42 checks, all passed):
  health, readiness, system information, register (201/409/400), login (200/401), me (200/401),
  refresh rotation and reuse detection (200/401), logout and refresh-after-logout (204/401),
  project create/list/get/update/delete (201/200/200/204), ownership rejection (403) for
  another researcher, reviewer read-only access, administrator project management, and the
  `--promote-admin` command followed by administrator user management
  (list, role change, self-role rejection, deactivate and reactivate).
- All temporary test users, projects and refresh tokens were deleted afterwards. The
  development database holds the three roles and no user.

Not verified: `docker compose`, Redis, and a real AI service (none is implemented yet).
