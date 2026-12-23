# Project structure

## Solution projects

| Project                     | Type              | References                                        |
|-----------------------------|-------------------|---------------------------------------------------|
| `ZabanLab.Domain`           | class library     | none                                              |
| `ZabanLab.Shared`           | class library     | none                                              |
| `ZabanLab.Application`      | class library     | Domain, Shared, FluentValidation, DI abstractions |
| `ZabanLab.Infrastructure`   | class library     | Application, Domain, Shared, ASP.NET Core framework, EF Core, Npgsql, Identity, JWT, Redis cache |
| `ZabanLab.Api`              | web application   | Application, Infrastructure, Shared, OpenAPI, Swagger UI, API versioning |
| `ZabanLab.UnitTests`        | xUnit             | Application, Domain, Infrastructure, Shared       |
| `ZabanLab.IntegrationTests` | xUnit             | Api, EF Core InMemory, real PostgreSQL            |

The solution file is `apps/api/ZabanLab.sln`. Package versions are centralised in
`Directory.Packages.props` (Central Package Management), and shared build settings are in
`Directory.Build.props` (net10.0, nullable enabled, implicit usings).

## File map

```
src/ZabanLab.Domain/
  Common/                 Entity, AuditableEntity, DomainException, DomainValidationException,
                          DomainErrorCodes
  Modules/Identity/       RoleNames, RefreshToken
  Modules/Projects/       ResearchProject, ProjectStatus, ProjectAccessRules, ProjectRole,
                          ProjectPermission, ProjectMember, ProjectReview, ReviewStatus,
                          ProjectActivity, ProjectActivityType
  Modules/TextAnalysis/   TextAnalysisRecord, AnalysisType, AnalysisStatus
  Modules/AiModels/       AiModel, ModelStatus
  Modules/ApiKeys/        ApiKey
  Modules/Evaluation/     EvaluationRun, EvaluationStatus

src/ZabanLab.Application/
  Common/Messaging/       IRequest, ICommand, IQuery, IRequestHandler, ISender, Sender, Unit
  Common/Abstractions/    ICurrentUser, IDateTimeProvider, ICacheService, IJwtTokenService,
                          IUserAccountService, IRefreshTokenStore, IRefreshTokenService,
                          IAiServiceClient, ISystemInfoProvider
  Common/Exceptions/      RequestValidationException, NotFoundException, ConflictException,
                          UnauthorizedException, ForbiddenException, ExternalServiceException
  Common/Models/          Ai contracts, SystemRuntimeInfo
  Modules/Identity/       UserProfileDto, AuthResultDto, AuthTokenFactory, IdentityAuthorization,
                          RegisterUser, Login, RefreshToken, Logout, GetCurrentUser,
                          UpdateProfile, ListUsers, GetUserById, ChangeUserStatus,
                          ChangeUserRoles
  Modules/Projects/       repository contracts, ProjectAuthorization, ProjectDto,
                          ProjectMemberDto, ProjectReviewDto, ProjectActivityDto, DeletedProjectDto,
                          ProjectListFilter, CreateProject, GetProjectById, ListProjects,
                          UpdateProject, DeleteProject,
                          Members/ (list, add, change role, remove),
                          Reviews/ (submit, withdraw, list, decide, my reviews),
                          Activity/GetProjectActivity, Audit/ListDeletedProjects
  Modules/System/         GetSystemInfoQuery + handler, SystemInfoDto
  DependencyInjection.cs  handler and validator registration

src/ZabanLab.Infrastructure/
  Options/                JwtOptions, AiServiceOptions, RedisOptions, DatabaseOptions
  Identity/               ApplicationUser, ApplicationRole, UserAccountService
  Authentication/         JwtTokenService, RefreshTokenService, JwtBearerErrorResponses
  Services/               HttpContextCurrentUser, SystemDateTimeProvider,
                          DistributedCacheService, AiServiceClient
  Persistence/            ZabanLabDbContext, configurations (projects, members, reviews,
                          activity, refresh tokens included), repositories (projects, members,
                          reviews, activity, refresh tokens), ProjectWorkflowExecutor,
                          DatabaseInitializer, AdministratorBootstrapper, design-time factory,
                          migrations, health checks

apps/api/ZabanLab.Api/
  Program.cs              logging, DI, versioning, CORS, rate limiting, pipeline, endpoints,
                          --promote-admin command
  Endpoints/              HealthEndpoints, SystemEndpoints, AuthEndpoints, UserEndpoints,
                          ProjectEndpoints, ProjectMemberEndpoints, ProjectReviewEndpoints,
                          ProjectActivityEndpoints, ProjectAuditEndpoints, RateLimitPolicies
  Middleware/             CorrelationIdMiddleware, ExceptionHandlingMiddleware
  OpenApi/                BearerSecuritySchemeDocumentTransformer,
                          BearerSecurityRequirementOperationTransformer,
                          BearerSecurityRequirementOperationFilter,
                          VersionedPathDocumentTransformer, VersionedPathDocumentFilter,
                          ApiDocumentPaths
  Services/               SystemInfoProvider
  Configuration/          ApiVersions
  Options/                RateLimitingOptions, CorsOptions
  appsettings*.json       non-secret settings per environment

tests/ZabanLab.UnitTests/
  Domain/                 ResearchProject, ProjectWorkflowDomain, RefreshToken, ProjectAccessRules
  Application/            identity validators, login, register, refresh, user management,
                          project, membership, review, activity and audit handlers
  Infrastructure/, Shared/, TestDoubles/

tests/ZabanLab.IntegrationTests/
  ZabanLabApiFactory.cs     real pipeline + EF Core InMemory (probes and routing)
  PostgresApiFactory.cs     real pipeline + real PostgreSQL (authentication, projects, users)
  TestSupport/              registration, login, token and role helpers
  Endpoints/                health, system info, OpenAPI, auth, projects, user management,
                          collaboration, reviews, activity, soft delete and audit
```

## Naming conventions

- One public type per file, file named after the type.
- Entity invariants are enforced in private constructors and static factories (`Create`,
  `Register`, `Issue`).
- Requests are named `XxxCommand` / `XxxQuery`, handlers `XxxCommandHandler`.
- DTOs end with `Dto` and are `record` types.
- Async methods end with `Async`; every async method takes a `CancellationToken`.
- No entity is ever returned from an endpoint.
