# Local development

## 1. Requirements

| Tool            | Version | Note                                                             |
|-----------------|---------|------------------------------------------------------------------|
| .NET SDK        | 10.0.4xx| Installed on this machine at `C:\Users\arash\.dotnet10`           |
| PostgreSQL      | 17+     | Installed on this machine: 19.0, service `postgresql-x64-19`      |
| dotnet-ef       | 10.0.16 | Global tool, `C:\Users\arash\.dotnet\tools`                        |
| Redis           | 7       | Optional, off by default                                          |
| Docker Desktop  | any     | Optional, runs PostgreSQL + Redis + API together                  |

The .NET 10 SDK is not in the machine PATH. Add it for the current shell:

```powershell
$env:PATH = "C:\Users\arash\.dotnet10;C:\Users\arash\.dotnet\tools;$env:PATH"
$env:DOTNET_ROOT = "C:\Users\arash\.dotnet10"
dotnet --version    # 10.0.405
```

Make it permanent for your user account:

```powershell
[Environment]::SetEnvironmentVariable(
  "PATH",
  "C:\Users\arash\.dotnet10;C:\Users\arash\.dotnet\tools;" + [Environment]::GetEnvironmentVariable("PATH", "User"),
  "User")
```

## 2. Restore, build, test

```powershell
cd D:\Projects\ZabanLab
dotnet restore apps/api/ZabanLab.sln
dotnet build   apps/api/ZabanLab.sln
dotnet test    apps/api/ZabanLab.sln
```

Run one test group:

```powershell
dotnet test tests/ZabanLab.UnitTests --filter "FullyQualifiedName~RefreshTokenCommandHandler"
dotnet test tests/ZabanLab.IntegrationTests --filter "FullyQualifiedName~ProjectEndpointTests"
```

The integration tests need the PostgreSQL test database (see step 3). Without a reachable
database they fail with a clear message; they do not silently skip.

## 3. Database

Option A - Docker (start PostgreSQL and Redis only):

```powershell
cd D:\Projects\ZabanLab
docker compose up -d postgres redis
```

Option B - local PostgreSQL installation. On this machine PostgreSQL 19 already has the
role, the development database and the test database, and both migrations are applied.

Create the role and both databases once:

```sql
CREATE ROLE zabanlab LOGIN PASSWORD 'your_password';
CREATE DATABASE zabanlab_dev   OWNER zabanlab;
CREATE DATABASE zabanlab_tests OWNER zabanlab;
```

Connect with the PostgreSQL tools (add them to PATH for the current shell):

```powershell
$env:PATH = "C:\Program Files\PostgreSQL\19\bin;$env:PATH"
$env:PGPASSWORD = "your_password"
psql -h localhost -U zabanlab -d zabanlab_dev -c "\dt"
```

Store the connection strings as user secrets. They never enter the repository:

```powershell
cd D:\Projects\ZabanLab
dotnet user-secrets set "ConnectionStrings:Default" "Host=localhost;Port=5432;Database=zabanlab_dev;Username=zabanlab;Password=your_password" --project apps/api/ZabanLab.Api
dotnet user-secrets set "ConnectionStrings:Tests"   "Host=localhost;Port=5432;Database=zabanlab_tests;Username=zabanlab;Password=your_password" --project apps/api/ZabanLab.Api
dotnet user-secrets set "Jwt:SigningKey" "a_random_value_with_at_least_32_characters" --project apps/api/ZabanLab.Api
```

Apply the committed migrations (safe to repeat):

```powershell
$env:ConnectionStrings__Default = "Host=localhost;Port=5432;Database=zabanlab_dev;Username=zabanlab;Password=your_password"

dotnet ef database update `
  --project src/ZabanLab.Infrastructure `
  --startup-project apps/api/ZabanLab.Api
```

Then `/api/v1/health/ready` returns 200.

Optional: let the API migrate and seed roles on start:

```powershell
$env:Database__MigrateOnStartup = "true"
$env:Database__SeedRolesOnStartup = "true"
```

## 4. Run the API

```powershell
cd D:\Projects\ZabanLab
dotnet run --project apps/api/ZabanLab.Api
```

- URL: `http://localhost:5080`
- Swagger UI: `http://localhost:5080/swagger` (Development only by default; set
  `Swagger__Enabled=true` to expose it in another environment)
- OpenAPI document: `http://localhost:5080/openapi/v1.json`
- Environment: `Development` (from `Properties/launchSettings.json`)
- Settings: `appsettings.json` + `appsettings.Development.json` + user secrets

Check the endpoints:

```powershell
curl http://localhost:5080/api/v1/health
curl http://localhost:5080/api/v1/system/info
curl http://localhost:5080/api/v1/health/ready
```

Notes:

- `/api/v1/health` returns 200 even when PostgreSQL is down.
- `/api/v1/health/ready` returns 503 when PostgreSQL is down. This is correct.
- Without `Jwt:SigningKey`, Development generates a random key at startup and logs tokens
  that stop working after a restart. Set the secret to keep them stable.

## 5. Try the authentication flow

```powershell
$base = "http://localhost:5080/api/v1"

$register = @{ email = "researcher@example.org"; password = "Str0ng!Password123"; displayName = "Researcher" } | ConvertTo-Json
Invoke-RestMethod -Method Post -Uri "$base/auth/register" -ContentType "application/json" -Body $register

$login = @{ email = "researcher@example.org"; password = "Str0ng!Password123" } | ConvertTo-Json
$tokens = Invoke-RestMethod -Method Post -Uri "$base/auth/login" -ContentType "application/json" -Body $login

$headers = @{ Authorization = "Bearer $($tokens.accessToken)" }
Invoke-RestMethod -Uri "$base/auth/me" -Headers $headers

# create and read a project
$project = @{ name = "Persian hate speech"; description = "First study"; objectives = "Measure toxicity"; methodology = "Annotated tweets" } | ConvertTo-Json
$created = Invoke-RestMethod -Method Post -Uri "$base/projects" -Headers $headers -ContentType "application/json" -Body $project
Invoke-RestMethod -Uri "$base/projects" -Headers $headers
Invoke-RestMethod -Uri "$base/projects/$($created.id)" -Headers $headers

# rotate the refresh token
$refresh = @{ refreshToken = $tokens.refreshToken } | ConvertTo-Json
Invoke-RestMethod -Method Post -Uri "$base/auth/refresh" -ContentType "application/json" -Body $refresh
```

## 6. First administrator

There is no default administrator. Register an account, then promote it:

```powershell
dotnet run --project apps/api/ZabanLab.Api -- --promote-admin researcher@example.org
```

The API prints whether the promotion worked and exits. Log in again to receive a token with
the `Administrator` role. A role change made through the API revokes that user's refresh
tokens, so the client must sign in again.

## 7. Secrets for local work

User secrets live outside the repository (`%APPDATA%\Microsoft\UserSecrets\zabanlab-api`).
The `UserSecretsId` is set in `apps/api/ZabanLab.Api/ZabanLab.Api.csproj`.

```powershell
cd D:\Projects\ZabanLab
dotnet user-secrets list  --project apps/api/ZabanLab.Api
dotnet user-secrets clear --project apps/api/ZabanLab.Api
```

Never put a password or a signing key in `appsettings*.json`, in the repository, or in a
prompt that gets committed.

## 8. Docker (full stack)

```powershell
Copy-Item .env.example .env
# edit POSTGRES_PASSWORD and Jwt__SigningKey in .env
docker compose up --build
```

The API is then reachable at `http://localhost:5080`, PostgreSQL at port 5432 and Redis at 6379.
Migrations and role seeding are enabled for the container.

## 9. Working with migrations

```powershell
$env:ConnectionStrings__Default = "Host=localhost;Port=5432;Database=zabanlab_dev;Username=zabanlab;Password=your_password"

dotnet ef migrations add AddDatasets `
  --project src/ZabanLab.Infrastructure `
  --startup-project apps/api/ZabanLab.Api `
  --output-dir Persistence/Migrations

dotnet ef migrations has-pending-model-changes `
  --project src/ZabanLab.Infrastructure `
  --startup-project apps/api/ZabanLab.Api
```

After a schema change, also update the Fluent API configuration in
`src/ZabanLab.Infrastructure/Persistence/Configurations`.

## 10. AI service integration

`IAiServiceClient` is implemented by `AiServiceClient` and calls:

- `GET {AiService__BaseUrl}/health`
- `POST {AiService__BaseUrl}/api/v1/analyze`

Both return JSON described by `AiServiceModels.cs`. Point `AiService__BaseUrl` at the Python
service when it exists. No inference runs in this repository.

### Analysis worker (Phase 5.4)

The `AnalysisWorker` hosted service processes `Pending` analysis runs from PostgreSQL in
the API process. It is enabled by default in `appsettings.json` and disabled in
`appsettings.Testing.json`. Configuration keys (environment variables use `__`):

| Key | Default | Meaning |
|---|---|---|
| `AnalysisWorker__Enabled` | `true` in API appsettings, `false` in Testing | Start the in-process worker |
| `AnalysisWorker__PollIntervalMilliseconds` | `1000` | Idle poll delay; minimum 10 ms |
| `AnalysisWorker__LeaseSeconds` | `180` | Lease length; when enabled it must be greater than `AiService__ProcessingTimeoutSeconds` plus a 5-second safety margin (startup validation fails fast otherwise) |
| `AnalysisWorker__ChunkSize` | `20` | Documents loaded and processed per page (1 to 100) |
| `AnalysisWorker__WorkerId` | generated per process | Stable `LockedBy` name for logs and leases |

Each lease-sensitive repository operation locks the `analysis_runs` row, checks PostgreSQL time, and requires `Status=Processing`, the matching `LockedBy`, and an unexpired `LockedUntilUtc` in one short transaction. The processor persists all six Python metadata fields on the first response and validates later/reclaimed responses against them; the input snapshot table is validated before processing and before completion. Result rows are authoritative for counters, so retries may move a document between `Failed` and `Completed` without duplicates.

The worker uses the existing `IPersianNlpClient.ProcessAsync` per document and needs the
Phase 5 AI service settings (`AiService__BaseUrl` and `AiService__ApiKey` plus optional
`AiService__*` timeouts) for real processing. Without a reachable Python service, runs are
marked `Failed` with `analysis.external_service_failed` and the safe message `The AI service
is unavailable.`; earlier completed document results remain readable. Start a new run after
the service recovers.

Local tests need no live Python service:

- `dotnet test tests/ZabanLab.UnitTests/ZabanLab.UnitTests.csproj` covers domain rules, handlers,
  configuration canonicalization and `AnalysisRunProcessor` with an in-memory NLP client.
- `dotnet test tests/ZabanLab.IntegrationTests/ZabanLab.IntegrationTests.csproj` uses the
  PostgreSQL test database (`zabanlab_tests`, migrated automatically).
  `AnalysisRunRepositoryIntegrationTests` tests real PostgreSQL row-lock lease ownership,
  stale-worker rejection, concurrent claims, persisted metadata recovery, result-status
  transitions, input snapshot mismatches and unique constraints directly. `AnalysisRunEndpointTests` uses
  `AnalysisPostgresApiFactory` with the worker enabled and `FakeAnalysisWorkerNlpClient`, so
  create/worker/result flows run end to end without Python. The real-service test stays
  skipped unless its environment variables are set.

Apply the migration to a development database with `database update` (Section 9). The test
database is migrated by the test factory.

## 11. Troubleshooting

| Symptom                                        | Cause and fix                                                             |
|------------------------------------------------|---------------------------------------------------------------------------|
| `No database connection string is configured`  | Set `ConnectionStrings__Default` or the user secret.                       |
| `The test database does not exist`             | `CREATE DATABASE zabanlab_tests OWNER zabanlab;`                           |
| `Jwt:SigningKey is missing` outside Development| Set `Jwt__SigningKey` with at least 32 characters.                         |
| `/health/ready` returns 503                    | PostgreSQL is not running, or the connection string is wrong.              |
| 401 on every call                              | Token expired (60 minutes) or missing. Log in again.                       |
| 401 after refresh                              | The old refresh token was reused: every session of that user was revoked.  |
| 403 on a project                               | The project belongs to another researcher, or the action needs an administrator. |
| 429 Too Many Requests                          | Rate limit hit. Login, register and refresh allow 10 per minute per address.|
| `dotnet` command not found                     | Add `C:\Users\arash\.dotnet10` to PATH (step 1).                           |
| Port 5080 in use                               | `dotnet run --project apps/api/ZabanLab.Api --urls http://127.0.0.1:5081`  |
