# API conventions

## Routing

- Every public endpoint lives under `/api/v{version}`: `/api/v1/health`.
- Versioning uses the URL segment (`UrlSegmentApiVersionReader`). `v1` is the only version.
- Unversioned paths return 404. Version headers `api-supported-versions` and
  `api-deprecated-versions` are reported.
- Endpoint groups are created in `Program.cs` with `NewApiVersionSet()`.
- Adding v2: add `new ApiVersion(2, 0)` to the version set, add `ApiVersions.All`, and group
  new endpoints under a new map group.

## HTTP status codes

| Situation                              | Status |
|----------------------------------------|--------|
| Successful read                        | 200    |
| Successful update                      | 200    |
| Created resource                       | 201    |
| Successful delete or logout            | 204    |
| Validation failure (request or domain) | 400    |
| Not authenticated, bad credentials, bad or reused refresh token | 401 |
| Authenticated but not allowed          | 403    |
| Not found                              | 404    |
| Conflict with current state            | 409    |
| Rate limit exceeded                    | 429    |
| Unexpected error                       | 500    |
| AI service or other dependency failure | 502    |
| Readiness check failed                 | 503    |

## Error contract

```json
{
  "success": false,
  "error": {
    "code": "validation.failed",
    "message": "One or more validation errors occurred.",
    "type": "Validation",
    "details": {
      "Name": ["A project name is required."],
      "traceId": ["0af7651916cd43dd8448eb211c80319c"]
    }
  }
}
```

Error codes are stable strings in `ZabanLab.Shared.Errors.ErrorCodes` and
`ZabanLab.Domain.Common.DomainErrorCodes`.

`401` and `403` answers from the authentication layer use the same shape, so a client parses
one contract for every failure.

Success payloads are returned directly (no envelope) for reads, because the shape is already
defined by the DTO.

## DTOs

- Requests and responses are `record` types. Domain entities are never serialized.
- Property names use camelCase (ASP.NET Core default).
- Identity internals (password hash, security stamp, concurrency stamp) never appear in a
  response.

## Endpoints

| Method | Path                              | Auth                     | Response                        |
|--------|-----------------------------------|--------------------------|---------------------------------|
| GET    | `/api/v1/health`                  | none                     | `HealthResponse`                |
| GET    | `/api/v1/health/ready`            | none                     | `ReadinessResponse` (200/503)   |
| GET    | `/api/v1/system/info`             | none                     | `SystemInfoDto`                 |
| POST   | `/api/v1/auth/register`           | none, rate limited       | `UserProfileDto` (201)          |
| POST   | `/api/v1/auth/login`              | none, rate limited       | `AuthResultDto`                 |
| POST   | `/api/v1/auth/refresh`            | none, rate limited       | `AuthResultDto`                 |
| POST   | `/api/v1/auth/logout`             | bearer                   | 204                             |
| GET    | `/api/v1/auth/me`                 | bearer                   | `UserProfileDto`                |
| GET    | `/api/v1/users/me`                | bearer                   | `UserProfileDto`                |
| PUT    | `/api/v1/users/me`                | bearer                   | `UserProfileDto`                |
| GET    | `/api/v1/users`                   | `Administrator`          | `PagedResult<UserProfileDto>`   |
| GET    | `/api/v1/users/{id}`              | `Administrator` or self  | `UserProfileDto`                |
| POST   | `/api/v1/users/{id}/activate`     | `Administrator`          | `UserProfileDto`                |
| POST   | `/api/v1/users/{id}/deactivate`   | `Administrator`          | `UserProfileDto`                |
| PUT    | `/api/v1/users/{id}/roles`        | `Administrator`          | `UserProfileDto`                |
| POST   | `/api/v1/projects`                | `Researcher` or `Administrator` | `ProjectDto` (201)       |
| GET    | `/api/v1/projects`                | bearer                   | `PagedResult<ProjectDto>`       |
| GET    | `/api/v1/projects/{id}`           | bearer + ownership       | `ProjectDto`                    |
| PUT    | `/api/v1/projects/{id}`           | bearer + ownership       | `ProjectDto`                    |
| DELETE | `/api/v1/projects/{id}`           | bearer + ownership       | 204                             |

`/api/v1/health` is a liveness probe: it does not touch PostgreSQL. `/api/v1/health/ready`
runs the `database` check with a 3 second timeout.

## Authentication examples

```powershell
# register
$body = @{ email = "user@example.org"; password = "Str0ng!Password123"; displayName = "Researcher" } | ConvertTo-Json
Invoke-RestMethod -Method Post -Uri "http://localhost:5080/api/v1/auth/register" -ContentType "application/json" -Body $body

# login
$login = @{ email = "user@example.org"; password = "Str0ng!Password123" } | ConvertTo-Json
$tokens = Invoke-RestMethod -Method Post -Uri "http://localhost:5080/api/v1/auth/login" -ContentType "application/json" -Body $login
$headers = @{ Authorization = "Bearer $($tokens.accessToken)" }

# current profile
Invoke-RestMethod -Uri "http://localhost:5080/api/v1/auth/me" -Headers $headers

# rotate the refresh token
$refresh = @{ refreshToken = $tokens.refreshToken } | ConvertTo-Json
Invoke-RestMethod -Method Post -Uri "http://localhost:5080/api/v1/auth/refresh" -ContentType "application/json" -Body $refresh
```

## Project query parameters

| Parameter       | Default        | Rule                                                  |
|-----------------|----------------|-------------------------------------------------------|
| `page`          | `1`            | at least 1                                            |
| `pageSize`      | `20`           | 1 to 100                                              |
| `status`        | none           | `Draft`, `Active` or `Archived`                       |
| `search`        | none           | case-insensitive part of the title                    |
| `sortBy`        | `createdAtUtc` | `name`, `status`, `createdAtUtc`, `updatedAtUtc`      |
| `sortDirection` | `desc`         | `asc` or `desc`                                       |

A researcher always sees only their own projects. Reviewers and administrators see every
project.

## OpenAPI and Swagger UI

- Built-in document: `GET /openapi/v1.json` (OpenAPI 3.1), generated by
  `Microsoft.AspNetCore.OpenApi`.
- Swagger document: `GET /swagger/v1/swagger.json`, generated by
  `Swashbuckle.AspNetCore` 10.3.1 and used by Swagger UI.
- Swagger UI: `GET /swagger`. It redirects to `/swagger/index.html`. Swagger UI is enabled in
  Development and disabled by default in other environments. Set `Swagger:Enabled` to `true`
  to expose it outside Development.
- Both documents declare the `Bearer` scheme (HTTP bearer, JWT). Operations that require a
  caller have a `security` requirement for `Bearer`; anonymous operations do not.
- Both documents show versioned routes with the current version (`/api/v1/...`).
- Every operation carries a summary, a description and the status codes it can return.
- The documents contain no signing key, password or other secret.

To call an authenticated endpoint in Swagger UI:

1. Start the API and open `http://localhost:5080/swagger`.
2. Call `POST /api/v1/auth/login` (or register first and then log in).
3. Copy `accessToken` from the response.
4. Click **Authorize**, paste the token into the Value field and click **Authorize**.
5. Open an authenticated operation, click **Try it out**, then **Execute**.

To use the JSON documents in another tool:

1. Open `http://localhost:5080/openapi/v1.json` or
   `http://localhost:5080/swagger/v1/swagger.json`.
2. Paste the URL or content into any OpenAPI viewer, for example
   `https://editor.swagger.io`, or import it into Postman or Insomnia.

## Adding an endpoint

1. Add a command or query plus handler in `ZabanLab.Application/Modules/<Module>`.
2. Add a FluentValidation validator next to the command.
3. If persistence is needed, add a method to a module-specific repository interface.
4. Implement it in `ZabanLab.Infrastructure` and add a migration if the schema changes.
5. Map the endpoint in `ZabanLab.Api/Endpoints`, dispatch with `ISender`, and add
   `.RequireAuthorization(...)` when the data is not public.
6. Add a unit test for the handler and an integration test for the route.
