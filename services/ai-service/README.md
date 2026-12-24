# ZabanLab AI Service

Internal service-to-service Persian NLP service for ZabanLab.

Status: **Milestone 5.1 foundation only**. This service has no normalization,
tokenization, statistics or model endpoints yet. Those arrive in Milestone 5.2.
The ASP.NET Core API is not changed in 5.1.

## Scope of 5.1

- FastAPI application factory and entry point.
- Environment settings through `pydantic-settings` with secret handling.
- Structured JSON logging.
- Correlation ID middleware (`X-Correlation-ID`).
- Liveness `GET /health` and readiness `GET /ready`.
- Versioned internal API base `/api/v1` with Bearer service authentication.
- Consistent JSON error shape.
- Pytest tests and Docker files. No database, no user accounts, no NLP rules.

## Requirements

- Python 3.12 (`requires-python = ">=3.12,<3.14"`).
- `uv` 0.13 or newer.

## Local setup

```powershell
cd D:\Projects\ZabanLab\services\ai-service
uv sync
```

`uv` uses the committed `uv.lock` and `.python-version` (3.12).

Copy `.env.example` to `.env` for local runs and set a long random
`AI_SERVICE_API_KEY` (at least 32 characters). Never commit `.env` or a real key.

Run the service:

```powershell
uv run uvicorn app.main:app --host 127.0.0.1 --port 8000 --no-access-log
```

Run tests:

```powershell
uv run pytest
```

## Endpoints

| Method | Route | Auth | Purpose |
|---|---|---|---|
| GET | `/health` | none | Liveness. Returns status and service version. |
| GET | `/ready` | none | Readiness. Returns 200 or 503. |
| GET | `/api/v1/info` | service Bearer | Service/contract/pipeline version information. |

`/docs` and `/openapi.json` are available only in development and test
environments. They are disabled in production. Health endpoints never need the
service key and never expose configuration values.

## Service authentication

All routes under `/api/v1` require:

```
Authorization: Bearer <AI_SERVICE_API_KEY>
```

- The key must have at least 32 characters and no whitespace.
- Comparison uses constant time.
- In production (anything other than development/test), a missing or invalid key
  stops startup.
- In development/test, a missing key lets health checks work but protected routes
  fail closed with `503 service.not_configured`.
- This service key is separate from ZabanLab user JWT authentication. The Python
  service never accepts user tokens and has no user or project model.

## Error shape

All errors use this JSON shape:

```json
{
  "error": {
    "code": "auth.unauthorized",
    "message": "A valid service API key is required.",
    "details": null,
    "correlationId": "abc123"
  }
}
```

`details` appears only when present. Responses never include stack traces,
document text, configuration values or secrets.

## Configuration

Environment variables use the `AI_` prefix. See `.env.example` for placeholders.

| Variable | Default | Purpose |
|---|---|---|
| `AI_ENVIRONMENT` | `development` | `development`, `test` or `production` |
| `AI_LOG_LEVEL` | `INFO` | `DEBUG`, `INFO`, `WARNING`, `ERROR` or `CRITICAL` |
| `AI_SERVICE_VERSION` | `0.1.0` | Service version reported by health/info |
| `AI_CONTRACT_VERSION` | `1` | Internal API contract version |
| `AI_PIPELINE_VERSION` | `foundation` | Placeholder until 5.2 sets the pipeline version |
| `AI_SERVICE_API_KEY` | empty | Shared service Bearer key (required outside dev/test) |
| `AI_MAX_TEXT_LENGTH` | `100000` | Prepared limit for 5.2 |
| `AI_MAX_BATCH_ITEMS` | `100` | Prepared limit for 5.2 |
| `AI_MAX_BATCH_CHARACTERS` | `1000000` | Prepared limit for 5.2 |

## Docker

Build and run from the service directory:

```powershell
docker build -t zabanlab-ai-service:0.1.0 .
docker run --rm -p 127.0.0.1:8000:8000 -e AI_SERVICE_API_KEY=<long-random-key> zabanlab-ai-service:0.1.0
```

The image runs as a non-root user and exposes port 8000 inside the container.
The service must stay on the private Docker network and must not be published
publicly. Docker Compose integration and ASP.NET Core connection are later
milestones. Check the Docker build on a machine where Docker is available; the
5.1 development machine may not have Docker installed.

## Not in 5.1

- Persian normalization, tokenization, statistics or Hazm/Parsivar.
- `/api/v1/normalize`, `/tokenize`, `/statistics`, `/process` or `/analyze`.
- ASP.NET Core changes, `AnalysisRun`, migrations, workers, Redis or brokers.
