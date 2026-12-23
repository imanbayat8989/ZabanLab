# Environment variables

Configuration follows the standard .NET rules:

1. Environment variables (highest priority for containers and CI)
2. User secrets (local development)
3. `appsettings.{Environment}.json`
4. `appsettings.json`

Environment variable names use `__` (double underscore) for configuration sections, for
example `Jwt__SigningKey` maps to `Jwt:SigningKey`.

## Required outside Development

| Variable                     | Example                                                                     | Purpose                        |
|------------------------------|-----------------------------------------------------------------------------|--------------------------------|
| `ConnectionStrings__Default` | `Host=localhost;Port=5432;Database=zabanlab;Username=zabanlab;Password=...` | PostgreSQL connection          |
| `Jwt__SigningKey`            | 32+ random characters (base64 is fine)                                      | HMAC-SHA256 token signing key  |

The API fails at startup with a clear message if either is missing in a non-Development
environment.

## Tests

| Variable                  | Purpose                                                              |
|---------------------------|----------------------------------------------------------------------|
| `ZABANLAB_TEST_POSTGRES`  | Connection string of the test database (`zabanlab_tests`). If it is not set, the tests read the user secret `ConnectionStrings:Tests`. |

## Application settings

| Variable                          | Default                  | Purpose                                          |
|-----------------------------------|--------------------------|--------------------------------------------------|
| `ASPNETCORE_ENVIRONMENT`          | `Production`             | Host environment                                  |
| `ASPNETCORE_URLS`                 | `http://localhost:5080`  | Listening addresses                               |
| `Application__Name`               | `ZabanLab API`           | Name shown by `/api/v1/system/info`               |

## JWT

| Variable                            | Default             | Purpose                                |
|-------------------------------------|---------------------|----------------------------------------|
| `Jwt__Issuer`                       | `ZabanLab`          | `iss` claim and validation             |
| `Jwt__Audience`                     | `ZabanLab.Clients`  | `aud` claim and validation             |
| `Jwt__AccessTokenLifetimeMinutes`   | `60`                | Access token lifetime                  |
| `Jwt__RefreshTokenLifetimeDays`     | `14`                | Refresh token lifetime, in days        |
| `Jwt__ClockSkewSeconds`             | `30`                | Accepted clock difference              |

## Database

| Variable                            | Default | Purpose                                        |
|-------------------------------------|---------|------------------------------------------------|
| `Database__MigrateOnStartup`        | `false` | Apply migrations on host start                 |
| `Database__SeedRolesOnStartup`      | `false` | Create roles `Administrator`, `Researcher`, `Reviewer` |
| `Database__CommandTimeoutSeconds`   | `30`    | EF command timeout                             |

## AI service (Python FastAPI, prepared only)

| Variable                    | Default                 |
|-----------------------------|-------------------------|
| `AiService__BaseUrl`        | `http://localhost:8000` |
| `AiService__TimeoutSeconds` | `30`                    |
| `AiService__ApiKey`         | empty                   |

## Redis

| Variable                  | Default          | Purpose                                  |
|---------------------------|------------------|------------------------------------------|
| `Redis__Enabled`          | `false`          | Use Redis instead of in-memory cache     |
| `Redis__ConnectionString` | `localhost:6379` | Redis endpoint                           |
| `Redis__InstanceName`     | `ZabanLab:`      | Key prefix                               |
| `Redis__DefaultTtlMinutes`| `10`             | Default cache lifetime                   |

## HTTP

| Variable                      | Default | Purpose                                |
|-------------------------------|---------|----------------------------------------|
| `Cors__AllowedOrigins__0`     | none    | Allowed browser origin (repeat index for more) |
| `RateLimiting__PermitLimit`   | `120`   | Requests per window per client address |
| `RateLimiting__WindowSeconds` | `60`    | Window length                          |
| `RateLimiting__AuthPermitLimit` | `10`  | Login, register and refresh per window |
| `RateLimiting__AuthWindowSeconds` | `60` | Window length for authentication     |
| `Security__UseHttpsRedirection` | `false` | Enable HTTPS redirection middleware  |
| `Swagger__Enabled`           | `false` (`true` in Development) | Expose Swagger UI at `/swagger` and the document at `/swagger/v1/swagger.json` |

## Docker compose (`.env`)

| Variable           | Purpose                     |
|--------------------|-----------------------------|
| `POSTGRES_DB`      | Database name               |
| `POSTGRES_USER`    | Database user               |
| `POSTGRES_PASSWORD`| Database password           |
| `Jwt__SigningKey`  | Signing key for the API     |
| `AiService__BaseUrl`| AI service address         |

`docker compose` reads `.env` automatically. Copy `.env.example` to `.env` and change every
secret before use.
