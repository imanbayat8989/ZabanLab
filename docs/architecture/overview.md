# Architecture overview

## Goals

1. Keep domain rules free of frameworks, databases and HTTP.
2. Make each use case (command or query) a single, testable class.
3. Keep one deployable unit (modular monolith), not microservices.
4. Make the later Python AI service a replaceable external dependency.

## Layers

```
+-------------------------------------------------------+
| ZabanLab.Api                                          |
|   minimal API endpoints, auth pipeline, middleware,   |
|   rate limiting, CORS, OpenAPI, health, composition   |
+---------------------------+---------------------------+
                            |
+---------------------------v---------------------------+
| ZabanLab.Infrastructure                               |
|   EF Core + PostgreSQL, Identity stores, JWT signer,  |
|   repository implementations, AI HTTP client, cache   |
+---------------------------+---------------------------+
                            |
+---------------------------v---------------------------+
| ZabanLab.Application                                  |
|   commands, queries, handlers, validators, DTOs,      |
|   abstractions (interfaces the outside must provide)  |
+---------------------------+---------------------------+
                            |
+---------------------------v---------------------------+
| ZabanLab.Domain     entities, enums, invariants       |
|                     no project references             |
+-------------------------------------------------------+

ZabanLab.Shared  (Result, Error, ApiResponse, PagedResult) - referenced by all.
```

Dependency rules:

- Domain references nothing. It even owns its own error codes, so it does not depend on
  `ZabanLab.Shared`.
- Application references Domain and Shared, plus FluentValidation and DI abstractions.
- Infrastructure references Application, Domain, Shared and the ASP.NET Core framework
  (for Identity and JWT), but no API code.
- Api references Application, Infrastructure and Shared. It is the only composition root.

## Request flow

```
HTTP request
  -> CorrelationIdMiddleware       (X-Correlation-ID, logging scope)
  -> ExceptionHandlingMiddleware   (one JSON error contract)
  -> CORS / rate limiter
  -> Authentication (JWT) / Authorization (role policies)
  -> Endpoint (thin: build request, call ISender, map result)
  -> ISender
       -> FluentValidation validators for the request
       -> IRequestHandler (use case)
            -> Ownership and role rules (for example ProjectAccessRules)
            -> Domain entity behaviour
            -> Application abstractions (repository, user accounts, refresh tokens,
               clock, current user, AI client)
  -> Infrastructure implementations behind those abstractions
```

Route policies answer "may this kind of user call this route?". The handler answers "may this
user touch this row?". Both are needed for resource-level security.

Project workflow changes (membership, submission, withdrawal, decisions, deletion) run inside
`IProjectWorkflowExecutor`. The locked variant uses one PostgreSQL transaction with a project
row lock, so membership changes and review submission cannot race.

Endpoints contain no business rules. They create a request object, dispatch it, and map the
outcome to HTTP. The exception handler maps failures to status codes.

## CQRS without MediatR

The project uses a small in-house dispatcher (`ISender`, `IRequest<,>`, `IRequestHandler<,>`)
instead of MediatR:

- one handler per request, registered automatically by scanning the Application assembly;
- FluentValidation validators run before the handler, inside the same DI scope;
- no extra package, no licensing risk, no pipeline behaviour framework.

If a cross-cutting pipeline (transactions, logging, metrics) becomes necessary, add it in
`Sender` or replace `Sender` with MediatR. Handlers would not change.

## Modules

The code is organised by business module inside each layer (`Identity`, `Projects`,
`TextAnalysis`, `AiModels`, `ApiKeys`, `Evaluation`, `System`). Today the modules share one
DbContext and one database. A module can later be extracted into its own schema or service,
because it does not share tables with other modules.

| Module              | State in this delivery                                            |
|---------------------|-------------------------------------------------------------------|
| Identity and access | Register, login, refresh rotation, logout, profile, JWT, roles, policies. |
| User management     | Paged list, details, profile update, activate, deactivate, role change. |
| Research projects   | CRUD, soft delete, project roles and membership, review rounds and decisions, audit activity, pagination and search. |
| Text analysis       | Entity + status machine. The AI call is prepared, not implemented. |
| AI model management | Entity + lifecycle rules. No endpoints.                            |
| Model evaluation    | Entity + metric rules. No endpoints.                              |
| API key management  | Entity that stores only a hash. No issuing endpoint.               |
| Reporting           | Database fields exist for metrics; no reporting module yet.        |

The point of this list is that the foundation exists and is deliberate. Modules are added
per feature slice: endpoint -> command/query -> handler -> domain -> configuration -> test.

## Mapping

DTOs are mapped with small explicit extension methods (`ProjectMappings.ToDto`). No
AutoMapper, no reflection mapping: the mapping is visible, fast and refactor-safe.

## Cross-cutting concerns

| Concern              | Implementation                                                   |
|----------------------|------------------------------------------------------------------|
| Errors               | Exception handling middleware -> `ApiResponse`/`ApiError`.        |
| Validation           | FluentValidation in the Application layer, domain rules in Domain.|
| Auditing             | `AuditableEntity` stamped in `SaveChangesAsync`.                  |
| Time                 | `IDateTimeProvider`, so tests control the clock.                  |
| Identity of caller   | `ICurrentUser` over `HttpContext.User`.                           |
| Caching              | `ICacheService` over `IDistributedCache` (memory now, Redis later).|
| External AI service  | `IAiServiceClient` + typed `HttpClient`.                          |
| Health               | `DatabaseHealthCheck` with a 3 second probe timeout.              |
| Logging              | Built-in logging; JSON console outside Development with scopes.    |
