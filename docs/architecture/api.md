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
| GET    | `/api/v1/projects/{id}`           | bearer + ownership/membership | `ProjectDto`              |
| PUT    | `/api/v1/projects/{id}`           | bearer + ownership/membership | `ProjectDto`              |
| DELETE | `/api/v1/projects/{id}`           | bearer + ownership       | 204 (soft delete)               |
| GET    | `/api/v1/projects/{projectId}/members` | bearer + project access | `ProjectMemberDto[]`        |
| POST   | `/api/v1/projects/{projectId}/members` | Owner or Administrator | `ProjectMemberDto` (201)       |
| PUT    | `/api/v1/projects/{projectId}/members/{userId}` | Owner or Administrator | `ProjectMemberDto`   |
| DELETE | `/api/v1/projects/{projectId}/members/{userId}` | Owner or Administrator | 204                  |
| POST   | `/api/v1/projects/{projectId}/submit-for-review` | Owner or Administrator | `ProjectDto`         |
| POST   | `/api/v1/projects/{projectId}/withdraw-review` | Owner or Administrator | `ProjectDto`           |
| GET    | `/api/v1/projects/{projectId}/reviews` | Owner/Admin or project Reviewer | `ProjectReviewDto[]`       |
| POST   | `/api/v1/projects/{projectId}/reviews/{reviewId}/decision` | Assigned eligible Reviewer | `ProjectReviewDto` |
| GET    | `/api/v1/projects/{projectId}/activity` | Admin or project member | `PagedResult<ProjectActivityDto>` |
| GET    | `/api/v1/reviews/mine`            | `Reviewer`               | `PagedResult<ProjectReviewDto>` |
| GET    | `/api/v1/projects/deleted`        | `Administrator`          | `PagedResult<DeletedProjectDto>` |

`/api/v1/health` is a liveness probe: it does not touch PostgreSQL. `/api/v1/health/ready`
runs the `database` check with a 3 second timeout.

## Phase 4 dataset and corpus endpoints

Phase 4 adds dataset, version, document, asset, validation, activity and admin audit routes.
All require a bearer token and apply the project membership rules from the approved design.

| Method | Path | Auth / state | Response |
|--------|------|--------------|----------|
| POST | `/api/v1/projects/{projectId}/datasets` | Admin, Owner, Collaborator; project writable | `DatasetDto` (201) |
| GET | `/api/v1/projects/{projectId}/datasets` | Admin or project member; `includeDeleted` Admin only | `PagedResult<DatasetDto>` |
| GET | `/api/v1/projects/{projectId}/datasets/{datasetId}` | Admin or project member; `includeDeleted` Admin only | `DatasetDto` |
| PUT | `/api/v1/projects/{projectId}/datasets/{datasetId}` | Admin, Owner, Collaborator; Draft/Active dataset; project writable | `DatasetDto` |
| DELETE | `/api/v1/projects/{projectId}/datasets/{datasetId}` | Admin, Owner; project writable; soft delete | 204 |
| POST | `/api/v1/projects/{projectId}/datasets/{datasetId}/deprecate` | Admin, Owner; Active dataset; no Draft; project writable | `DatasetDto` |
| POST | `/api/v1/projects/{projectId}/datasets/{datasetId}/archive` | Admin, Owner; project writable | `DatasetDto` |
| GET | `/api/v1/projects/{projectId}/datasets/{datasetId}/versions` | Admin or project member; Viewer sees Published only | `PagedResult<DatasetVersionDto>` |
| POST | `/api/v1/projects/{projectId}/datasets/{datasetId}/versions` | Admin, Owner, Collaborator; Draft/Active dataset; no Draft | `DatasetVersionDto` (201) |
| GET | `/api/v1/projects/{projectId}/datasets/{datasetId}/versions/{versionNumber}` | Admin or project member; Viewer Published only | `DatasetVersionDto` |
| PUT | `/api/v1/projects/{projectId}/datasets/{datasetId}/versions/{versionNumber}` | Admin, Owner, Collaborator; Draft version | `DatasetVersionDto` |
| POST | `/api/v1/projects/{projectId}/datasets/{datasetId}/versions/{versionNumber}/discard` | Admin, Owner, Collaborator; Draft version | `DatasetVersionDto` |
| POST | `/api/v1/projects/{projectId}/datasets/{datasetId}/versions/{versionNumber}/validate` | Admin, Owner, Collaborator; Draft version | `DatasetValidationRunDto` (201) |
| GET | `/api/v1/projects/{projectId}/datasets/{datasetId}/versions/{versionNumber}/validation-runs` | Admin or project member; Viewer Published only | `PagedResult<DatasetValidationRunSummaryDto>` |
| GET | `/api/v1/projects/{projectId}/datasets/{datasetId}/versions/{versionNumber}/validation-runs/{runId}` | Admin or project member; Viewer Published only | `DatasetValidationRunDto` |
| POST | `/api/v1/projects/{projectId}/datasets/{datasetId}/versions/{versionNumber}/publish` | Admin, Owner; Draft version; latest Passed run at current revision | `DatasetVersionDto` |
| GET | `/api/v1/projects/{projectId}/datasets/{datasetId}/versions/{versionNumber}/documents` | Admin or project member; Viewer Published only | `PagedResult<DatasetDocumentSummaryDto>` |
| POST | `/api/v1/projects/{projectId}/datasets/{datasetId}/versions/{versionNumber}/documents` | Admin, Owner, Collaborator; Draft version; 1..500 JSON documents | `DatasetDocumentBatchResultDto` (201) |
| PUT | `/api/v1/projects/{projectId}/datasets/{datasetId}/versions/{versionNumber}/documents/{documentId}` | Admin, Owner, Collaborator; Draft version; project writable | `DatasetDocumentDto` |
| GET | `/api/v1/projects/{projectId}/datasets/{datasetId}/versions/{versionNumber}/documents/{documentId}` | Admin or project member; Viewer Published only | `DatasetDocumentDto` |
| DELETE | `/api/v1/projects/{projectId}/datasets/{datasetId}/versions/{versionNumber}/documents/{documentId}` | Admin, Owner, Collaborator; Draft version | 204 |
| GET | `/api/v1/projects/{projectId}/datasets/{datasetId}/versions/{versionNumber}/assets` | Admin or project member; Viewer Published only | `PagedResult<DatasetAssetDto>` |
| POST | `/api/v1/projects/{projectId}/datasets/{datasetId}/versions/{versionNumber}/assets` | Admin, Owner, Collaborator; Draft version; multipart one file | `DatasetAssetDto` (201) |
| GET | `/api/v1/projects/{projectId}/datasets/{datasetId}/versions/{versionNumber}/assets/{assetId}` | Admin or project member; Viewer Published only | `DatasetAssetDto` |
| GET | `/api/v1/projects/{projectId}/datasets/{datasetId}/versions/{versionNumber}/assets/{assetId}/download` | Admin or project member; Viewer Published only | file stream |
| DELETE | `/api/v1/projects/{projectId}/datasets/{datasetId}/versions/{versionNumber}/assets/{assetId}` | Admin, Owner, Collaborator; Draft version | 204 |
| GET | `/api/v1/projects/{projectId}/datasets/{datasetId}/assets/{assetId}` | Same as versioned asset metadata route | `DatasetAssetDto` |
| GET | `/api/v1/projects/{projectId}/datasets/{datasetId}/assets/{assetId}/download` | Same as versioned download route | file stream |
| DELETE | `/api/v1/projects/{projectId}/datasets/{datasetId}/assets/{assetId}` | Same as versioned asset deletion route | 204 |
| GET | `/api/v1/projects/{projectId}/datasets/{datasetId}/activity` | Admin or project member; `includeDeleted` Admin only | `PagedResult<DatasetActivityDto>` |
| GET | `/api/v1/datasets/deleted` | Administrator only | `PagedResult<DeletedDatasetDto>` |

Short asset routes have no version segment. The server resolves the owning version of the asset
inside the dataset. All authorization, visibility, state and response rules stay the same as
the versioned routes. If the asset does not exist in the dataset, the request still goes
through the existing handler, so an unauthorized caller gets 403 before any 404.

Asset upload accepts only `multipart/form-data` with fields `assetType` and one `file` part.
A request with another content type returns 415. A malformed or too-large form returns 413.
The response never contains a storage key or a physical path.

Dataset document update (`PUT .../documents/{documentId}`) rules:

- Allowed only on a Draft version in a writable project (`Draft`, `Active`, `ChangesRequested`).
- Allowed roles: Owner, Collaborator and Administrator. Project Reviewer, Viewer and global non-members are rejected with 403.
- Request body: `{ "externalId": string | null, "title": string | null, "text": string }`. The request replaces all three editable fields. Optional values are trimmed or stored as null. Text is preserved exactly as supplied.
- The handler recalculates `CharacterCount` and the lowercase SHA-256 `TextHash` from the new UTF-8 text, validates the text and optional fields again, checks `ExternalId` uniqueness in the version, writes `DocumentUpdated` activity and increments `ContentRevision` exactly once.
- The increment happens even when the submitted values equal the stored values. The update and increment run in the same project-locked transaction, so concurrent edits serialize safely and publish sees the new revision.
- Published and Discarded versions are immutable. A PUT on them returns 409. Document PUT never changes `DatasetVersionId` or moves a document between versions.
- Response is the updated `DatasetDocumentDto`, including recalculated `characterCount` and `textHash`. No storage key or internal path appears in any JSON.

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

A researcher sees projects they own or belong to as a member. Reviewers and administrators
see every project. Soft-deleted projects are excluded from this list for everyone.

## Collaboration and review rules

- `GET /projects/{id}`: the owner, project members, global Reviewers and administrators can
  read a non-deleted project.
- `PUT /projects/{id}`: the owner, a `Collaborator` member or an administrator can edit
  content. Only the owner or an administrator can change status. `Status` accepts `Draft`,
  `Active` and `Archived`; review states use the review endpoints. Content is read-only in
  `UnderReview`, `Approved` and `Archived`.
- `DELETE /projects/{id}`: soft delete. Normal reads return 404 afterwards. Members, reviews
  and activity stay in the database for audit.
- Project roles: `Owner`, `Collaborator`, `Reviewer`, `Viewer`. The `Owner` row is created
  with the project and cannot be changed or removed.
- Membership assignment: `Collaborator` needs global `Researcher` or `Administrator`;
  `Reviewer` needs global `Reviewer`; `Viewer` needs any active account. The owner role
  cannot be assigned. A caller cannot assign themselves as `Reviewer`.
- A `Reviewer` member with a `Pending` review in the current round cannot be removed or
  demoted (409). Archived projects reject membership changes (409).
- `submit-for-review`: allowed from `Active` or `ChangesRequested`. Every project `Reviewer`
  member must exist, be active and still hold the global `Reviewer` role. If no eligible
  reviewer exists, the API returns 400 with the `Reviewers` detail key. Each submission
  creates round `ReviewRound + 1` and one `Pending` assignment per eligible reviewer.
- `withdraw-review`: returns the project to `Active` and cancels pending reviews of the
  current round. The round number stays and is not reused.
- `decision`: `Approve` or `RequestChanges`. Only the assigned reviewer can decide, and the
  caller must be active, hold the global `Reviewer` role and be a project `Reviewer` member.
  `Administrator` status does not bypass these checks. `RequestChanges` requires a comment,
  cancels other pending reviews of the round and moves the project to `ChangesRequested`.
- `reviews` and `activity` accept `includeDeleted=true` for administrators only. Other
  callers receive 403.
- Review rounds are listed newest first. Filter with `?round=N`. Round numbers increase per
  project and never repeat.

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
