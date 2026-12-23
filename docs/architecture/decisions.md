# Architecture decisions

Format: decision, context, consequence. Dates: December 2026.

## ADR-001 - Clean Architecture with four layers plus Shared

**Decision.** Separate Domain, Application, Infrastructure and Api, and keep `Shared` free of
dependencies.
**Context.** The platform must stay testable without a database, an HTTP server or the AI
service, and the Python service will change over time.
**Consequence.** The Domain project references nothing. The Domain owns its own error codes
instead of using `ZabanLab.Shared.Errors`, because a reference to Shared would break the rule.

## ADR-002 - Modular monolith, one database

**Decision.** One deployable API, one DbContext, one migration history, modules organised by
folder.
**Context.** The project is academic and open source; microservices would add operational cost
without a proven need.
**Consequence.** Modules are separated by code and tables, not by network boundaries. A module
can be extracted later because no module reads another module's tables through its own
repositories.

## ADR-003 - In-house CQRS dispatcher instead of MediatR

**Decision.** Implement `ISender`, `IRequest<,>` and `IRequestHandler<,>` with a reflection-based
dispatch and FluentValidation pre-processing.
**Context.** MediatR 13 and later require a commercial licence; the required behaviour is small
and well understood.
**Consequence.** No third-party mediator dependency. Handlers stay identical if MediatR is
adopted later. The trade-off is a small amount of reflection code in `Sender`.

## ADR-004 - Minimal APIs instead of controllers

**Decision.** Use `MapGroup` and typed endpoint methods.
**Context.** .NET 10 minimal APIs support filters, OpenAPI and endpoint metadata; the surface is
small.
**Consequence.** Less ceremony, faster startup. Business logic stays in the Application layer.

## ADR-005 - Explicit mapping instead of AutoMapper

**Decision.** Map entities to DTOs with small extension methods.
**Context.** The mapping surface is small and changes with the domain.
**Consequence.** No runtime mapping configuration, no reflection, compile-time errors when a
property changes.

## ADR-006 - One DbContext for Identity and domain data

**Decision.** `ZabanLabDbContext` inherits from `IdentityDbContext`.
**Context.** Users are referenced by identity fields in most modules; a second context would
prevent simple transactions and join queries.
**Consequence.** Identity and domain data live in the same PostgreSQL database. Identity tables
are renamed to snake_case names for consistency.

## ADR-007 - Startup database switches default to off

**Decision.** `Database:MigrateOnStartup` and `Database:SeedRolesOnStartup` default to false.
**Context.** The API must start and answer health and system endpoints on a machine with no
PostgreSQL; production migrations belong to a pipeline.
**Consequence.** A new environment needs one migration command, or configuration to enable
startup migration. No default user or password is ever created.

## ADR-008 - Secrets only from environment or user secrets

**Decision.** `appsettings.json` holds no secrets. Production fails fast when the connection
string or JWT key is missing. Development uses an ephemeral JWT key when none is configured.
**Context.** The repository is public on GitHub.
**Consequence.** Local clones start without extra setup; deployments must set two environment
variables.

## ADR-009 - JWT access tokens plus rotating refresh tokens

**Decision.** Issue HMAC-SHA256 access tokens from `IJwtTokenService` and validate them with
`AddJwtBearer`. Persist refresh tokens as SHA-256 hashes in `refresh_tokens` and rotate them
on every refresh call.
**Context.** Access tokens cannot be revoked, so a long session needs a second, revocable
credential. Storing raw tokens would turn a database leak into stolen sessions.
**Consequence.** Access tokens live 60 minutes; refresh tokens live 14 days, are stored only
as hashes, and are revoked on logout, on reuse, on deactivation and on a role change. Rotation
is one compare-and-set `UPDATE` inside a transaction, so a token can be used once.
Superseded the earlier "refresh tokens later" decision (December 2026, phase 2).

## ADR-010 - Redis-ready cache abstraction

**Decision.** Depend on `ICacheService` over `IDistributedCache`; use Redis only when
`Redis:Enabled` is true, otherwise in-memory distributed cache.
**Context.** Redis integration is planned, not needed yet; requiring a Redis server would
complicate local development.
**Consequence.** Enabling Redis is a configuration change, no code change.

## ADR-011 - AI service behind one interface

**Decision.** `IAiServiceClient` with `CheckHealthAsync` and `AnalyzeTextAsync`; implemented by a
typed `HttpClient` with base URL, timeout and optional bearer key.
**Context.** The Python FastAPI service is developed separately and its contract may change
before its first release.
**Consequence.** The API layer never knows HTTP details of the AI service. Failures become
`ExternalServiceException`, mapped to HTTP 502.

## ADR-012 - Two health probes

**Decision.** `/api/v1/health` is liveness and never touches the database; `/api/v1/health/ready`
checks PostgreSQL with a 3 second timeout.
**Context.** A single probe that checks the database would restart a healthy API during a
database outage.
**Consequence.** Load balancers use the readiness probe for routing, orchestrators use liveness
for restarts.

## ADR-013 - Built-in OpenAPI document plus Swashbuckle Swagger UI

**Decision.** Keep `Microsoft.AspNetCore.OpenApi` at `/openapi/v1.json`. Add
`Swashbuckle.AspNetCore` 10.3.1 for Swagger UI at `/swagger` and its document at
`/swagger/v1/swagger.json`. Swagger is enabled in Development and disabled by default in
other environments; `Swagger:Enabled` overrides it.
**Context.** The project needs an interactive page to send requests with a JWT. Swashbuckle
10.x uses `Microsoft.OpenApi` 2.x, the same version line as `.NET 10`, so both generators run
side by side.
**Consequence.** The existing OpenAPI endpoint and transformer stay in place. Both documents
use the same route metadata, summaries and Bearer requirements. Swagger UI adds one package;
11.x is not used because it requires `Microsoft.OpenApi` 3.x (see `api.md`).

## ADR-014 - Built-in logging with JSON format

**Decision.** Use `Microsoft.Extensions.Logging`, with a JSON console formatter outside
Development, scopes enabled, and correlation IDs.
**Context.** A logging pipeline (Serilog plus sinks) is a deployment choice; the foundation
needs structured output, not a specific vendor.
**Consequence.** Logs are structured and correlatable. Adopting Serilog or OpenTelemetry later
replaces one builder call.

## ADR-015 - Resource-level authorization inside the handlers

**Decision.** Keep role policies on the route and enforce ownership in the Application
handlers through `ProjectAccessRules`, a pure Domain rule type.
**Context.** A role policy answers "may this kind of user call this route?" but not "may this
user touch this row?" A researcher must not change another researcher's project.
**Consequence.** Every project use case checks the owner or the administrator role itself, so
a new endpoint cannot forget the rule. Reviewers read every project and change none.

## ADR-016 - Refresh token rotation with compare-and-set

**Decision.** Rotate with `UPDATE refresh_tokens SET RevokedAtUtc = ... WHERE TokenHash = @hash
AND RevokedAtUtc IS NULL` and require one affected row, inside the EF Core execution strategy.
**Context.** Two concurrent refresh calls with the same token must not both succeed. A
`xmin` row version column is not usable here: the column name collides with a PostgreSQL
system column, and the Npgsql helper extension is not available in this version.
**Consequence.** No extra column, no concurrency token, one statement decides the winner. The
loser is treated as a token replay: every session of that user is revoked. The explicit
transaction must run inside the retrying execution strategy, otherwise EF Core rejects it.

## ADR-017 - Real PostgreSQL integration tests

**Decision.** Run the feature integration tests against a real PostgreSQL database
(`zabanlab_tests`) and keep EF Core InMemory only for probe and routing tests.
**Context.** InMemory cannot run `ExecuteUpdate`, transactions or the retrying execution
strategy, so it would hide real defects.
**Consequence.** The tests need a database. The test host keeps the production `AddDbContext`
registration (including its retry policy) and only changes the connection string, so the tests
exercise the same persistence path as the application.

## ADR-018 - No default administrator; a promote command instead

**Decision.** The API never creates a user. `--promote-admin <email>` gives an existing
account the administrator role and exits.
**Context.** A seeded administrator with a default password is the most common production
vulnerability in projects of this kind.
**Consequence.** The first administrator must register through the normal endpoint and be
promoted on the server. The procedure needs shell access to the host, which is intended.
