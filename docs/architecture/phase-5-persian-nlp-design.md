# Phase 5 - Persian NLP and Text Analysis Design

Status: **approved for implementation**. Milestone 5.1 was authorized on 2026-12-24. Only
Milestone 5.1 is in scope now. Later milestones wait for review and explicit approval.

Design date: 2026-12-24. Approval date: 2026-12-24.

Inputs inspected:

- Branch `feature/phase-4-dataset-management`, latest commit
  `c26030d docs: finalize phase 4 dataset API documentation`, clean working tree.
- Phase 1-4 source, tests, migrations, Docker files and architecture documents.
- Public information on Persian NLP Python libraries. Web research evidence cutoff:
  2026-05-18. Versions and compatibility must be checked again in Milestone 5.1 when packages
  are pinned.

## Approval record (2026-12-24)

The architecture in this document is approved. The normalization policy for Phase 5.2 is
fixed as follows:

- Unicode NFC normalization.
- Arabic Yeh (U+064A) and Kaf (U+0643) map to Persian Yeh (U+06CC) and Kaf (U+06A9).
- Preserve ZWNJ (U+200C).
- Collapse repeated whitespace and trim leading and trailing whitespace.
- Preserve all digit scripts by default.
- Preserve diacritics and Tatweel by default.
- Preserve punctuation, URLs, emails, emojis, English and Finglish.
- Do not remove stop words.
- English lowercase conversion is optional and off by default.
- Digit conversion, diacritic removal, Tatweel removal, punctuation removal and stop-word
  removal are independent configurable options, all off by default.
- Preserve original text separately from normalized text.
- Default behavior must be minimally destructive.

Implementation decisions recorded for Milestone 5.1:

- Python runtime target is 3.12 (`requires-python = ">=3.12,<3.14"`), matching Hazm's
  supported range. The local test runtime is Python 3.12.16 installed through `uv`.
- Runtime dependencies are FastAPI, Uvicorn and pydantic-settings. Pydantic v2 comes with
  FastAPI. Test dependencies are pytest and httpx for FastAPI TestClient.
- Dependency management uses `uv` with a committed `uv.lock`.
- Service authentication uses a shared Bearer API key compared in constant time.
- Milestone 5.1 implements only the service foundation, health and readiness, auth, JSON
  logging, correlation IDs, error shape, tests and Docker files. No NLP rules are
  implemented in 5.1.

---

## 1. Current architecture assessment

### 1.1 Solution and layers

ZabanLab is a .NET 10 modular monolith with Clean Architecture boundaries:

```
+-------------------------------------------------------------+
| apps/api/ZabanLab.Api                                       |
|   minimal API endpoints, JWT auth, rate limiting, Swagger,  |
|   health, composition root                                  |
+---------------------------+---------------------------------+
                            |
+---------------------------v---------------------------------+
| src/ZabanLab.Infrastructure                                 |
|   EF Core + PostgreSQL, Identity, JWT, repositories,        |
|   local storage, IAiServiceClient typed HttpClient, cache   |
+---------------------------+---------------------------------+
                            |
+---------------------------v---------------------------------+
| src/ZabanLab.Application                                    |
|   commands, queries, handlers, validators, DTOs,            |
|   abstractions (IAiServiceClient, repositories, clock)      |
+---------------------------+---------------------------------+
                            |
+---------------------------v---------------------------------+
| src/ZabanLab.Domain                                         |
|   entities, enums, domain rules. No project references.     |
+-------------------------------------------------------------+

ZabanLab.Shared: ApiResponse, ApiError, ErrorCodes, PagedResult.
```

- Solution: `apps/api/ZabanLab.sln`. Shared build settings: `Directory.Build.props`
  (`net10.0`, nullable enabled, implicit usings). Central package versions:
  `Directory.Packages.props`.
- CQRS uses an in-house `ISender` / `IRequestHandler` dispatcher. FluentValidation runs
  before handlers. Endpoints stay thin.
- Errors use one JSON contract through `ExceptionHandlingMiddleware`. Status mapping:
  400 validation, 401 auth, 403 forbidden, 404 missing, 409 conflict, 429 rate limit,
  502 external service failure, 500 unexpected.
- Versioning is URL based (`/api/v1/...`) with `Asp.Versioning.Mvc`. OpenAPI is available
  from `/openapi/v1.json`; Swagger UI and `/swagger/v1/swagger.json` are enabled by
  configuration or Development.
- Correlation IDs are set by `CorrelationIdMiddleware` and flow into log scopes.
- PostgreSQL is accessed only by `ZabanLab.Infrastructure` through EF Core 10 and Npgsql.
  Migrations live in `src/ZabanLab.Infrastructure/Persistence/Migrations`.

### 1.2 Authentication, authorization and projects

- ASP.NET Core Identity with JWT access tokens and rotating refresh tokens.
- Global roles: `Administrator`, `Researcher`, `Reviewer`.
- Project roles: `Owner`, `Collaborator`, `Reviewer`, `Viewer`.
- Route policies answer coarse questions (is the caller authenticated, is the role allowed).
  Application handlers enforce resource rules through `ProjectAuthorization` and
  `DatasetAuthorization`.
- Project workflow mutations use one PostgreSQL transaction with a project row lock through
  `IProjectWorkflowExecutor`.

### 1.3 Dataset, version and document model

Phase 4 added:

- `Dataset`: belongs to a project, has `Status` (`Draft`, `Active`, `Deprecated`,
  `Archived`), soft delete and `LatestVersionNumber`.
- `DatasetVersion`: belongs to a dataset, has monotonic `VersionNumber`, `Status`
  (`Draft`, `Published`, `Discarded`), `ContentRevision`, provenance metadata and publish
  fields.
- `DatasetDocument`: belongs to a `DatasetVersion`, stores `Text` exactly as supplied
  (no Unicode normalization or trimming), plus `CharacterCount`, lower-case SHA-256
  `TextHash`, optional `ExternalId` and `Title`. Maximum text length is 100,000 characters.
- `DatasetAsset`: source files only. Assets are not parsed into documents in Phase 4.
- Validation runs and issues: immutable snapshot bound to `DatasetVersionId` and exact
  `ContentRevision`. Validation is synchronous and local (metadata, text, storage checks).
- Publishing requires a Draft version, no validation errors on the latest run at the current
  `ContentRevision`, and at least one document.
- **A Published version is immutable.** Published and Discarded versions reject further
  document, asset and metadata changes. The only lifecycle transition from `Published` is
  none; it is a frozen snapshot until the parent dataset is archived or soft-deleted.

### 1.4 How a published DatasetVersion can be consumed by AI

The Python service must **not** connect to PostgreSQL. Phase 4 already provides the stable
inputs needed by an AI service:

1. The ASP.NET Core API identifies the target with stable IDs: `ProjectId`, `DatasetId`,
   `DatasetVersionId`, integer `VersionNumber` and `ContentRevision`.
2. `IDatasetDocumentRepository.ListByVersionAsync(datasetVersionId)` can read the full
   document set for one version. `DatasetDocument.Text` is exact UTF-8 Persian text and
   `TextHash` is a stable SHA-256 over those exact bytes.
3. The Application layer resolves project access, dataset visibility and version state. An
   AI request is allowed only for a `Published` version through the normal published-version
   visibility rules. Draft versions never go to the AI service in Phase 5.
4. ASP.NET Core reads the document rows, builds bounded request chunks, and sends the text
   to the Python service over authenticated HTTP. PostgreSQL stays private to the .NET side.
5. Published snapshot immutability plus stored `TextHash` values let the API detect any
   input mismatch and make the analysis reproducible.
6. Assets are not read, parsed, extracted or sent in Phase 5. Uploaded archives and CSV/JSONL
   files stay source assets only.

This direct service-to-service flow is simpler and safer than shared credentials, network
access to PostgreSQL from the AI container, or database views. No technical reason exists
for Python to read the database.

### 1.5 Existing AI placeholders

Phase 1-4 already contain, but do not use:

- `TextAnalysisRecord` with classification types (`HateSpeech`, `Toxicity`, `Sentiment`,
  `TopicClassification`) and statuses (`Pending`, `Processing`, `Completed`, `Failed`).
- `Application/Common/Abstractions/IAiServiceClient.cs` with `CheckHealthAsync` and
  `AnalyzeTextAsync`.
- `Application/Common/Models/Ai/AiServiceModels.cs` with `AiAnalysisRequest`,
  `AiAnalysisResult` and `AiServiceHealth`.
- `Infrastructure/Services/AiServiceClient.cs`, a typed `HttpClient` that calls
  `GET health` and `POST api/v1/analyze`, sends `Authorization: Bearer <ApiKey>` when
  configured, and maps transport failures to `ExternalServiceException`.
- `AiServiceOptions` (`AiService:BaseUrl`, `TimeoutSeconds`, `ApiKey`).
- `docker-compose.yml` already passes `AiService__BaseUrl=http://ai-service:8000`, but no
  `ai-service` container exists yet.

These placeholders are for future classification inference. Phase 5 adds deterministic
Persian NLP preprocessing, tokenization, statistics and analysis-run management. Existing
classification placeholders must stay intact and compatible until a later phase uses them.

### 1.6 Docker, configuration and tests today

- `docker-compose.yml` defines `postgres`, `redis` and `api`. API image:
  `apps/api/ZabanLab.Api/Dockerfile` (multi-stage .NET build).
- `appsettings.json` contains no secrets. `AiService` section exists with an empty API key.
  `.env.example` documents `AiService__BaseUrl` and `AiService__ApiKey`.
- Unit tests: xUnit, fakes under `tests/ZabanLab.UnitTests/TestDoubles`, 344 passing tests.
- Integration tests: xUnit `WebApplicationFactory`, EF Core InMemory only for probes and
  routing, real PostgreSQL for feature tests, 92 passing tests.
- No Python code, `pyproject.toml`, CI pipeline or Python test tooling exists.
- Redis exists as an optional cache. It is not a queue and Phase 5 does not add a broker.

---

## 2. Product objectives and scope

### 2.1 Goal

Add the first real Persian NLP capability to ZabanLab:

- Normalize Persian text in a deterministic, versioned way while keeping the original text.
- Tokenize normalized text.
- Produce basic text statistics.
- Run these steps over a **Published DatasetVersion** and keep the run record and results
  reproducible.
- Keep NLP algorithms in the Python AI Service, and keep auth, ownership, orchestration and
  persistence in ASP.NET Core.

### 2.2 In scope for Phase 5

1. Persian text normalization pipeline with configurable behavior.
2. Character normalization for Arabic and Persian variants.
3. ZWNJ policy handling.
4. Whitespace normalization.
5. Persian and Arabic digit policy.
6. Punctuation normalization policy.
7. URL and special-token detection and optional masking.
8. Word tokenization and optional sentence boundaries.
9. Basic preprocessing options (for example diacritic handling, optional masking).
10. Text statistics over raw and normalized text.
11. FastAPI service with health, readiness, internal auth, versioned endpoints and Docker.
12. Typed ASP.NET Core client integration with mapping, timeouts, safe retries and health.
13. `AnalysisRun` persistence, asynchronous processing of a published version, status and
    result retrieval.
14. Tests, golden corpus evaluation and documentation.

### 2.3 Out of scope for Phase 5

- Classification, sentiment, hate speech, toxicity, topic, NER, POS, dependency parsing,
  embeddings, lemmatization or stemming endpoints. Existing placeholder models stay unused.
- Automatic extraction or parsing of assets (CSV, JSONL, TXT, ZIP) into documents.
- Frontend.
- Message broker, Redis queue, Celery, Kubernetes jobs or distributed scheduling.
- GPU inference, model training, large language models.
- Direct PostgreSQL access from Python.
- Changes to user accounts, project permissions or dataset ownership.
- Changes to published datasets, existing Phase 4 rows or migrations beyond the new tables
  approved in Milestone 5.4.
- Normalization during document storage. Stored document text stays exact and unchanged.

---

## 3. Python AI Service architecture

### 3.1 Technology choices

| Concern | Choice | Reason |
|---|---|---|
| Runtime | Python 3.12 | Hazm's current package metadata targets Python >=3.12, <3.14. 3.12 is mature and supported by FastAPI, Pydantic and common images. Recheck at 5.1. |
| API framework | FastAPI | Typed request/response models, dependency injection, test client, automatic schema for internal use. |
| Validation/models | Pydantic v2 | Strict schemas, `extra="forbid"`, enum options, clear 422 mapping. |
| Server | Uvicorn (one worker per container by default) | Simple process model; scale by running more containers. |
| Dependency management | `uv` with `pyproject.toml` and committed `uv.lock` | Reproducible installs, fast, lock file pins exact versions. |
| Configuration | `pydantic-settings` + environment variables | No secrets in tracked files; startup validation. |
| Logging | Python standard `logging` with a small JSON formatter, request/correlation ID field | Structured logs without a heavy logging framework. |
| Tests | `pytest` + FastAPI `TestClient` / `httpx` | Standard, fast, no running server needed for unit tests. |
| Lint/format (optional) | `ruff` | One tool for lint and format. Not required at runtime. |
| Persistence | None | Stateless service. No database driver, no ORM, no DB credentials. |

Do not add a database, Redis, Celery or model framework in Phase 5.

### 3.2 Proposed directory structure

```
services/ai-service/
  pyproject.toml
  uv.lock
  .python-version            # 3.12
  Dockerfile
  .dockerignore
  .env.example               # placeholders only, no real keys
  README.md
  app/
    __init__.py
    main.py                  # FastAPI app factory, middleware, router registration
    core/
      __init__.py
      config.py              # Settings (env vars), limits, API key validation
      logging.py             # JSON logging formatter and configuration
      correlation.py         # correlation ID context and sanitization
      errors.py              # ServiceError type
    api/
      __init__.py
      deps.py                # service Bearer auth dependency
      errors.py              # error response shape and exception handlers
      routes/
        __init__.py
        health.py            # GET /health, GET /ready
      v1/
        __init__.py
        router.py            # /api/v1 protected router and placeholder info route
    schemas/
      __init__.py
      common.py              # health, readiness, info and error models
      nlp.py                 # request/response DTOs (Milestone 5.2)
    nlp/
      __init__.py            # pure NLP package placeholder; no rules in 5.1
      pipeline.py            # Milestone 5.2: orchestrates normalize -> tokenize -> stats
      normalize.py           # Milestone 5.2: pure normalization rules
      tokenize.py            # Milestone 5.2: pure tokenizer and sentence splitter
      statistics.py          # Milestone 5.2: pure statistics
      special_tokens.py      # Milestone 5.2: URL, email, mention, hashtag handling
      config.py              # Milestone 5.2: NormalizationConfig, canonical hash
      version.py             # Milestone 5.2: PIPELINE_VERSION constants
  tests/
    conftest.py
    test_health.py
    test_ready.py
    test_auth.py
    test_correlation.py
    test_errors.py
    test_logging.py
    test_app_factory.py
  fixtures/                  # added with contract/golden fixtures in 5.2/5.5
```
```

NLP code under `app/nlp` must not import FastAPI, HTTP classes or settings. It takes plain
strings and Pydantic/plain config objects and returns plain result models. HTTP route
handlers only validate input, call the pipeline, and map output. This keeps the engine
usable from CLI scripts and tests without HTTP.

### 3.3 Service boundaries

Python service owns:

- Persian normalization rules and options.
- Tokenization, sentence boundaries and statistics.
- Deterministic pipeline version and configuration hash.
- Internal HTTP contract and its own validation limits.

Python service does **not** own:

- User accounts, passwords, JWTs of end users, roles or project membership.
- Project, dataset, document or analysis ownership.
- Authorization decisions about datasets.
- Persistence of analysis runs.
- Reading or writing PostgreSQL.
- Reading local asset storage.

The API never sends end-user JWTs, emails or display names to Python. It sends only a
service key, correlation ID, IDs and document text needed for processing.

### 3.4 Health and readiness

- `GET /health`: liveness. Returns 200 when the process is alive. No NLP work, no I/O.
  Body includes `status` and `version` so the existing `AiServiceClient.CheckHealthAsync`
  parsing keeps working:
  ```json
  { "status": "ok", "version": "0.1.0" }
  ```
- `GET /ready`: readiness. Checks the pipeline can be loaded and the service is ready to
  process a tiny fixed sample. Returns 200 or 503. Includes `status`, `version`,
  `pipelineVersion` and optional check details. No document content.
- Health endpoints need no API key. They expose no secrets and no configuration values.
- The API keeps `/api/v1/health/ready` focused on PostgreSQL. A separate AI probe endpoint is
  described in Section 6.

### 3.5 Internal authentication

- All processing routes require `Authorization: Bearer <AI_SERVICE_API_KEY>`.
- The key is read from environment variable `AI_SERVICE_API_KEY` in the AI service and from
  `AiService__ApiKey` in ASP.NET Core. They are the same shared secret.
- Compare tokens with `hmac.compare_digest` to avoid timing leaks.
- If the key is missing, the AI service refuses to start outside Development. Tests use a
  fixed test key.
- No end-user identity is forwarded. No OAuth, no mTLS required for the initial single-host
  Docker deployment. mTLS or network policy can be added later.
- `/health` and `/ready` remain anonymous for container probes.

### 3.6 Logging and limits

- JSON logs to stdout: timestamp, level, logger, message, correlation ID, request path,
  status, duration, pipeline version, item count.
- Never log full document text, request bodies, API keys or Authorization headers. Log IDs,
  lengths, counts and hashes instead.
- Request limits: maximum single text length (default 100,000 characters, same as
  `DatasetDocument.TextMaxLength`), maximum batch item count (default 100), maximum batch
  total characters (for example 1,000,000), request body limit in the server/proxy.
- Reject oversized or invalid payloads with structured errors; do not process partial
  requests silently.

---

## 4. Persian NLP library comparison and recommendation

### 4.1 Comparison

Research evidence cutoff is 2026-05-18. Verify versions, Python support and licenses again
when Milestone 5.1 pins packages.

| Library | Maintenance / Python | Dependencies and install | License | Strengths | Limitations and risks | Fit |
|---|---|---|---|---|---|---|
| **Hazm** | Active; latest release found 0.12.1 (2026-04-01). Package metadata requires Python >=3.12, <3.14. | NLTK, python-crfsuite, flashtext, tqdm, huggingface-hub; heavier optional extras. Base and `all` install modes exist. | MIT | Configurable normalizer, word and sentence tokenizers, custom word/verb files, stemming, lemmatization, other tools. Widely used in Persian research. | Defaults include aggressive options (digit conversion, special-character removal, repeated-character reduction, spacing edits) that can change data. Resource loading and extras add weight. Tokenizer quality is corpus-dependent. | Strong candidate for tokenization and lexical helpers behind an adapter. Not the source of truth for normalization policy. |
| **Parsivar** | Latest release found 0.2.3.1 (2024-01-02). Older activity. PyPI metadata says Python >=3.3; README mentions Python 2.7, so real modern compatibility needs testing. | NLTK and a fairly large wheel; spell checking needs extra resources; optional `libwapiti` for speed. | MIT | Rule-based normalization, half-space correction, date and Pinglish options, word/sentence tokenizer, stemming, POS/parsing. Optionally statistical spacing correction. | Lower release cadence. Normalization examples differ from Hazm (for example spaces before punctuation, Persian-to-ASCII digits). Reported mapping bugs (for example `ڤ` normalized as `ق`) show why library defaults must not be trusted blindly. | Useful as evaluation comparator. Do not make it a required runtime dependency without a specific need. |
| **DadmaTools** | PyPI metadata found Python >=3.11, <3.13; latest release found 2.3.6 (2025-08-14). | `pip install dadmatools`; full/model modes bring spaCy, PyTorch, Transformers and resources. | Apache-2.0 | Broad research toolkit: pipelines, datasets, embeddings, spaCy-compatible `Doc`, NER, parsing, sentiment, spell checking. | Much heavier than needed for normalization and tokenization. More runtime and model resources. Python range narrower than 3.12-only plan in some combos; verify. | Too heavy for Phase 5 scope. Revisit for a later model-driven phase. |
| **Shekar** | Recent project with paper and frequent 2025-2026 releases (1.5.3 found in March 2026). Metadata Python >=3.10. | `pip install shekar`; model-backed functions need extra runtime/models. Claims efficient CPU ONNX models. | MIT | Modular API, normalization, tokenization, morphology, NER, embeddings, spell checking. | Newer, less established in research than Hazm/Parsivar; independent comparative benchmarks not verified. Model footprint depends on features used. | Interesting future candidate. Not chosen for the first deterministic pipeline. |
| **ParsiNorm** | 2021 paper/repository; current maintenance and Python compatibility not verified. | Repository requirements; sentence path needs a separate tagger model. | MIT | Normalization for speech/TTS, dates, numbers, URLs, emails. | Speech-focused; not a drop-in general NLP pipeline; maintenance unknown. | Not selected. |
| **PersianG2P** | Small repository, current activity not verified. | `pip install PersianG2p`; uses Hazm and optional dictionary/neural prediction. | MIT | Grapheme-to-phoneme conversion. | Not a general normalizer or tokenizer. | Not relevant to Phase 5. |

### 4.2 Normalization differences that matter

- Hazm and Parsivar both correct Persian half-spacing (ZWNJ), but with different rules and
  resources. They can produce different strings for the same input.
- Their digit defaults differ: Hazm documents English-to-Persian digit conversion; Parsivar
  examples convert Persian numerals to ASCII.
- Their punctuation spacing differs: Parsivar examples place a space before punctuation,
  Hazm attaches punctuation to the preceding token.
- Both offer character normalization, but no evidence shows either resolves every
  Arabic/Persian code-point variant safely. Blind mappings can merge distinct letters.
- Both rely on linguistic resources and rules. Their default settings are designed for
  typical text cleanup, not for a research archive where transformations must be explicit,
  reversible by using the raw text, and reproducible.
- User research text may contain diacritics, tatweel, ZWNJ, Arabic letter variants, mixed
  English, URLs, emojis and colloquial forms. Removing or rewriting some of these can lose
  linguistic signals (for example diacritics, ZWNJ word-internal structure, `ة` vs `ه`).

### 4.3 Recommendation

Use **one runtime library plus a small custom normalization layer**:

1. **Custom, explicit normalization core** in `app/nlp/normalize.py`, based on a small,
   tested mapping table and regex rules. This gives full control over each transformation,
   clear options, deterministic output, idempotence tests and a stable pipeline version.
   Libraries keep hidden defaults and change behavior across releases.
2. **Hazm `WordTokenizer` (pinned version) as the primary tokenizer adapter**, with our own
   pre/post handling and token type classification. Keep the tokenizer behind an interface
   (`Tokenizer` protocol) so tests and future versions can replace it. Evaluate it against
   Parsivar and a simple rule-based tokenizer on the golden set in Milestone 5.2. If Hazm
   tokenization does not meet acceptance criteria on Persian research text, use a custom
   deterministic tokenizer; do not silently switch behavior.
3. **Parsivar is evaluation-only** in Phase 5. Do not ship it in the runtime image unless
   the golden-set comparison shows a clear, approved need (for example a specific spacing
   case that cannot be implemented in our rules).
4. Do not combine DadmaTools, Shekar or multiple normalizers in the first pipeline. They
   add dependencies and non-deterministic model/resource behavior without a current product
   requirement.

This recommendation avoids the "popular library = correct defaults" trap. Hazm gives a
tested Persian tokenizer; our code defines what normalization means for ZabanLab.

---

## 5. Normalization, tokenization and statistics specification

### 5.1 Core rules

1. Original input is never modified in place. Every response returns normalized output as a
   separate field. Stored `DatasetDocument.Text` stays untouched.
2. Every transformation runs in a fixed order. The order is part of the pipeline version.
3. Default behavior is conservative: normalization of code points and whitespace is on by
   default; changes that can delete linguistic information are opt-in unless stated.
4. Normalization must be deterministic: same input and same config produce byte-identical
   output.
5. Normalization should be idempotent: `normalize(normalize(x, c), c) == normalize(x, c)`.
   Each rule is tested for this property.
6. Configuration is explicit and versioned. A request can override approved options only
   with values accepted by the schema. The resolved config is stored with an analysis run.
7. `pipelineVersion` identifies the code and default behavior, for example
   `fa-normalize-1.0.0`. Any behavior change needs a new version. Old results keep their
   version.

### 5.2 Pipeline order for `standard_v1`

The default pipeline is named `persian_standard` with version `1.0.0`. The approved Phase 5.2
policy order is:

1. Validate input type, size and option values.
2. Unicode normalization to NFC. Does not remove ZWNJ (U+200C) or combining marks.
3. Map Arabic Yeh (U+064A) to Persian Yeh (U+06CC) and Arabic Kaf (U+0643) to Persian Kaf
   (U+06A9). No other character mapping is applied by default.
4. Apply independent optional transformations only when enabled: English lowercase
   conversion, digit script conversion, diacritic removal, Tatweel removal, punctuation
   removal and stop-word removal. All are off by default.
5. Preserve ZWNJ (U+200C), URLs, emails, emojis, English and Finglish text.
6. Normalize whitespace: convert line endings to LF, collapse repeated spaces and tabs to
   one space, and trim leading and trailing whitespace.
7. Return normalized text separately from original text, plus `pipelineVersion`,
   `configHash` and applied step list.

Punctuation variant normalization is not part of the approved default policy in 5.2.
Punctuation removal is an independent opt-in option only.

### 5.3 Always-applied versus configurable

| Step | Default (`persian_standard`) | Configurable? | Notes |
|---|---|---|---|
| Unicode NFC | Always on | No | Safe canonical composition; keeps ZWNJ and combining marks. |
| Arabic Yeh and Kaf map | Always on: `ي` (U+064A) -> `ی` (U+06CC), `ك` (U+0643) -> `ک` (U+06A9) | No | The only approved character map. Other Arabic letters (`ة`, `أ`, `إ`, `ؤ`, `ئ`, `ٱ`, `ۀ`, `ە`) stay unchanged. |
| ZWNJ | Preserve | No in `standard_v1` | U+200C is kept exactly as supplied. No insertion, deletion or normalization of ZWNJ is applied. Any future ZWNJ option needs approval and a new pipeline version. |
| Whitespace | Convert CRLF/CR to LF; collapse repeated spaces and tabs to one space; trim leading and trailing whitespace | Yes (`whitespaceMode`: `collapse` or `preserve`) | `collapse` is the approved default. `preserve` keeps internal whitespace but still trims the edges and normalizes line endings. Newlines are never silently deleted. |
| Digits | Preserve all digit scripts | Yes (`digitPolicy`: `preserve`, `latin`, `persian`, `arabic`) | Default `preserve` keeps Persian, Arabic-Indic and ASCII digits unchanged. Conversion is an independent opt-in option. Original digits remain in the raw text. |
| Diacritics | Preserve | Yes (`removeDiacritics: false`) | Harakat can carry pronunciation or grammar information. Removal is independent and off by default. |
| Tatweel | Preserve | Yes (`removeTatweel: false`) | Removal is independent and off by default. |
| Punctuation | Preserve | Yes (`removePunctuation: false`) | No punctuation normalization or removal by default. Removal is an independent opt-in option. |
| Stop words | Preserve (no stop-word removal) | Yes (`removeStopWords: false`) | Independent opt-in option for 5.2. No stop-word list is applied by default. The list and language scope need approval before enabling. |
| English lowercase | Preserve case | Yes (`lowercaseEnglish: false`) | Optional English-only lowercase conversion. Persian has no case; this must not change Persian letters. |
| URLs/emails/emojis/English/Finglish | Preserve | No default masking | These elements are preserved. URL/email/emoji masking or removal is not approved by default. No network access or URL fetching. |
| Control characters | Preserve | No | No silent deletion of control characters in the default policy. |

Rules that are **never** applied automatically in Phase 5:

- Automatic or dictionary-based ZWNJ insertion, deletion or normalization.
- Mapping `ة` to `ه`, `أ`/`إ`/`ؤ`/`ئ` to `ا`/`و`/`ی`, or deleting hamza forms.
- Transliteration, Pinglish conversion, stemming, lemmatization or spell correction.
- Digit script conversion, diacritic removal, Tatweel removal, punctuation removal,
  stop-word removal or English lowercase conversion unless their option is enabled.
- Masking URLs, emails, mentions or hashtags by default.
- URL fetching or content expansion.
- Converting Arabic/Persian digits to words or dates.
- Re-ordering text or removing repeated characters.

Each of these is destructive or ambiguous and belongs to a future opt-in pipeline after
evaluation.

### 5.4 Idempotence notes

- NFC, the Yeh/Kaf map, digit script mapping, diacritic removal, Tatweel removal,
  punctuation removal and whitespace collapsing are applied once to a fixed state and are
  idempotent.
- ZWNJ preservation leaves ZWNJ untouched. Any future ZWNJ operation must be tested for
  idempotence.
- English lowercase and stop-word removal are idempotent when enabled with fixed inputs.
- Tokenization is deterministic but not a transformation; tokenizing already tokenized text
  is not defined as idempotent.
- Tests must check idempotence for every supported config combination in the golden set.

### 5.5 Tokenization specification

Input: text after the requested normalization config. The tokenizer always reports offsets
against the normalized text used for tokenization.

Token object:

```json
{
  "index": 0,
  "text": "کتاب‌های",
  "type": "word",
  "start": 0,
  "end": 8
}
```

- `start` and `end` are Unicode code-point offsets in the normalized text. In Python,
  strings are code points, so offsets are direct indices. Document this clearly because
  .NET string indices are UTF-16 code units; API clients must not assume .NET indexing.
- Token types: `word`, `number`, `punctuation`, `url`, `email`, `mention`, `hashtag`,
  `symbol`, `emoji`. Unknown characters are `symbol` or `word` by the same deterministic
  rules; no token text is silently discarded.
- Default `word` mode:
  - Keep ZWNJ inside a word (for example `می‌رود` is one token).
  - Keep URLs and emails as single tokens when detected.
  - Split punctuation as separate tokens by default (`splitPunctuation: true`).
  - Preserve underscores or join verb prefixes only if the chosen tokenizer adapter does so
    consistently. Do not apply Hazm tokenizer's optional URL/email/number replacement by
    surprise; our pipeline controls masking through config.
- Optional `sentence` split mode: split on `.`, `!`, `?`, `؟`, `…` and newlines with a
  simple abbreviation/decimal guard list. Sentence offsets are also in normalized text.
  Sentence splitting is a heuristic and is versioned like the rest of the pipeline.
- Provide a `tokenizer` adapter interface. The first adapter wraps pinned Hazm
  `WordTokenizer` and falls back to a rule-based splitter if adapter init fails; fallback
  behavior is part of the pipeline version and must be tested.

### 5.6 Statistics specification

Statistics are pure counts over one text and config:

- `rawCharacterCount`: Unicode code points in the original text.
- `rawUtf8ByteCount`: UTF-8 byte length of the original text.
- `normalizedCharacterCount`: code points in normalized text.
- `normalizedUtf8ByteCount`: UTF-8 byte length of normalized text.
- `lineCount`: number of lines in normalized text.
- `sentenceCount`: from the sentence splitter.
- `tokenCount`: all tokens.
- `wordTokenCount`, `punctuationTokenCount`, `numberTokenCount`, `urlTokenCount`,
  `emailTokenCount`, `symbolTokenCount`: by token type.
- `uniqueWordCount`: case-sensitive unique word tokens after the same normalization.
  Case folding is not applied by default because Persian is caseless; Latin case is
  preserved unless a future option adds folding.
- `zwnjCount`: count of U+200C in raw and normalized text.
- `digitCount`: count of digit characters in raw and normalized text.
- `longestTokenLength`: maximum token character length.
- Optional `topWords`: bounded list (default off or top 20) with token and count. Never
  return unbounded lists by default.

All statistics are deterministic and derived from the exact text and config recorded in the
response.

---

## 6. ASP.NET Core integration architecture

### 6.1 Roles and boundaries

ASP.NET Core remains responsible for:

- JWT authentication of end users and role checks.
- Project membership, dataset authorization and published-version visibility.
- Reading documents from PostgreSQL and validating input state.
- Analysis run ownership, status, results and audit timestamps.
- Calling Python over the internal network and mapping failures to the public error
  contract.
- Public API versioning, OpenAPI, rate limiting and correlation IDs.

Python remains responsible for:

- Running the NLP pipeline and returning normalized text, tokens, statistics and pipeline
  metadata.
- Internal request validation and limits.
- Its own health and readiness.

### 6.2 Client abstraction

Keep `IAiServiceClient` untouched for existing classification placeholders. Add a new
Application abstraction, for example `IPersianNlpClient` in
`src/ZabanLab.Application/Common/Abstractions`:

```
IPersianNlpClient
  NormalizeAsync(NormalizeTextRequest, CancellationToken)
  TokenizeAsync(TokenizeTextRequest, CancellationToken)
  GetStatisticsAsync(TextStatisticsRequest, CancellationToken)
  ProcessBatchAsync(ProcessBatchRequest, CancellationToken)
  CheckHealthAsync(CancellationToken)
```

or one combined `ProcessAsync` plus focused methods if the endpoint surface needs them.
Application DTOs live under `src/ZabanLab.Application/Common/Models/Ai/` or a new
`Modules/TextAnalysis/` module and are plain records. The implementation
`PersianNlpClient` lives in `src/ZabanLab.Infrastructure/Services` and is registered as a
typed `HttpClient` in `AddAiServiceClient` / a new `AddPersianNlpClient` method, reusing
`AiServiceOptions`.

Typed client configuration:

- Base URL and timeout come from existing `AiService:BaseUrl` and
  `AiService:TimeoutSeconds`; allow a separate text-processing timeout if approved
  (for example `AiService:ProcessingTimeoutSeconds`, default 60). Existing health timeout
  stays short (for example 5 seconds).
- Send `Authorization: Bearer <AiService:ApiKey>` only when configured; fail startup in
  Production when the key is missing and the AI integration is enabled.
- Send `X-Correlation-ID` from the current HTTP context or generate one; forward only this
  header and the service key, never the caller's `Authorization`.
- Send `X-AI-Contract-Version: 1`. Responses include `contractVersion` and
  `pipelineVersion`; reject unknown major contract versions with a logged
  `ExternalServiceException`.
- Request JSON uses UTF-8 and camelCase. Configure `JsonSerializerDefaults.Web` as the
  existing client does; Persian text survives round trips unchanged.

### 6.3 Timeouts and retries

- Per-call timeout from configuration. Distinguish caller cancellation (`OperationCanceledException`
  when the request is aborted) from client timeout (`TaskCanceledException` from the
  HttpClient timeout).
- Retry only idempotent processing calls: normalize, tokenize, statistics, process batch.
  The Python service is stateless and deterministic, so repeating the same request is
  safe.
- Retry on transient transport failures, HTTP 408, 429 (honor `Retry-After`) and 5xx, with
  bounded attempts (for example 2 retries) and short exponential backoff with jitter.
- Do not retry 400, 401, 403, 413, 422 or contract mismatches. Those are configuration or
  input errors.
- Do not hold a database transaction open while waiting for HTTP retries. Read input,
  release the DB transaction, call Python, then persist results in a new short transaction.
- Use the existing built-in retry loop in the client unless the project approves a
  resilience package such as `Microsoft.Extensions.Http.Resilience`. Do not add it in
  Phase 5 without approval.

### 6.4 Error mapping

| Situation | Python | ASP.NET Core result |
|---|---|---|
| Invalid request schema/options | 422 structured error | 400 `validation.failed` when caused by API input; internal contract mismatch logged and 502 |
| Auth key missing/wrong | 401/403 | 502 `external_service.failed` (misconfiguration, no internal detail leaked) |
| Request too large | 413 | 400 or 413 with stable message, keeping existing API convention |
| Processing failure in Python | 500 structured error | 502 `external_service.failed` |
| Timeout | no response | 502 `external_service.failed` (do not leak internal URL or key) |
| Service unreachable | connection error | 502 `external_service.failed` |
| Caller disconnected | cancellation | Request aborted; no error response needed |

Python error body proposal:

```json
{
  "error": {
    "code": "nlp.invalid_input",
    "message": "The request is invalid.",
    "details": { "text": ["Text is required."] },
    "correlationId": "..."
  }
}
```

ASP.NET logs the Python code and correlation ID, never the full text, then returns the
existing `ApiResponse` shape. The existing `ExternalServiceException` already maps to 502.

### 6.5 Health monitoring

- Keep `GET /api/v1/health` (liveness) and `GET /api/v1/health/ready` (PostgreSQL probe)
  unchanged so Phase 1-4 behavior and tests remain intact.
- Add `GET /api/v1/health/ai` that calls the Python `/health` with a short timeout and
  returns a small response such as:
  ```json
  {
    "available": true,
    "serviceVersion": "0.1.0",
    "pipelineVersion": "1.0.0",
    "latencyMs": 12
  }
  ```
  It returns 200 with `available: false` or 503 when unavailable. It exposes no API key,
  base URL secrets or document data. It is anonymous like the other health routes. If the
  product prefers readiness to fail when AI is down, that is an open decision; default is
  not to fail API readiness because the API must stay usable for datasets without AI.
- Optional: add a Python readiness probe to Compose health checks. The API does not crash
  at startup when the AI service is down; processing endpoints return 502.

### 6.6 Version compatibility

- Both sides expose a contract version (`contractVersion: 1`) and a pipeline version
  (`pipelineVersion: "1.0.0"`).
- Compatible changes within one contract version: add optional response fields, add new
  endpoints, add optional config with defaults. Never change the meaning of existing
  fields.
- Breaking changes need a new contract version (`/api/v2` on the internal service and a new
  client path or header) and a compatibility window. ASP.NET logs the Python versions on
  every health check.
- Pipeline version changes do not require an API contract change; they change analysis
  results and must create a new `AnalysisRun` with the new `pipelineVersion`. Stored runs
  keep their old version and results.

### 6.7 Data flow

```
End user
  |  Bearer JWT, /api/v1/...
  v
ASP.NET Core API
  |-- authentication / authorization / project + dataset + published-version checks
  |-- read published documents from PostgreSQL (chunked by ID + order)
  |-- build internal request: IDs, text, options, contract version
  |
  |  HTTPS/HTTP on private Docker network
  |  Authorization: Bearer <service key>
  |  X-Correlation-ID: <id>
  v
Python FastAPI service
  |-- validate request and limits
  |-- run deterministic NLP pipeline (normalize/tokenize/statistics)
  |-- return per-item results + pipeline/config metadata
  |
  v
ASP.NET Core API
  |-- verify contract version, item IDs, input hashes/lengths, pipeline metadata
  |-- persist analysis status and results (PostgreSQL)
  |-- return public response / 202 status / results
```

For dataset analysis runs, the flow is split by a durable run record and a background
worker, described in Section 7. Python never calls ASP.NET.

---

## 7. Analysis management and persistence design

### 7.1 AnalysisRun model

New concept under `Modules/TextAnalysis` (without changing `TextAnalysisRecord` unless
approved). Proposed fields:

| Field | Type | Notes |
|---|---|---|
| `Id` | `uuid` | Primary key |
| `ProjectId` | `uuid` | FK to `research_projects` (`Restrict` in implementation); project must exist and not be deleted |
| `DatasetId` | `uuid` | FK to `datasets` (cascade or restrict, see notes) |
| `DatasetVersionId` | `uuid` | FK to `dataset_versions` (restrict or no cascade); must be `Published` |
| `DatasetVersionNumber` | `int` | Snapshot of version number for display |
| `ContentRevision` | `int` | Snapshot of version content revision at run creation |
| `AnalysisType` | string(40) | New values; see below |
| `PipelineVersion` | string(40) | From Python response, for example `persian_standard-1.0.0` |
| `ConfigurationSnapshot` | `jsonb` | Resolved request options plus limits/defaults; canonical JSON |
| `ConfigurationHash` | `char(64)` | Lower-case SHA-256 of canonical configuration JSON |
| `Status` | string(20) | `Pending`, `Processing`, `Completed`, `Failed` (maybe `Cancelled` later) |
| `InputCount` | `int` | Number of documents in the version at run start |
| `ProcessedCount` | `int` | Documents processed so far |
| `FailedCount` | `int` | Per-document failures if partial results are allowed |
| `OutputSummary` | `jsonb` | Versioned aggregate summary (counts, totals, top words etc.) |
| `SummarySchemaVersion` | `string(20)` | Schema version of `OutputSummary` |
| `RequestedByUserId` | `uuid` | Caller who created the run; nullable with `SET NULL` on user delete (preserve run history) |
| `ErrorCode` | string(64) | Optional stable failure code |
| `ErrorMessage` | string(500) | Optional short failure message; never includes document text or secrets |
| `LockedBy` | string(100) | Worker instance ID while processing; null otherwise |
| `LockedUntilUtc` | `timestamptz` | Lease expiry for crash recovery |
| `AttemptCount` | `int` | Processing attempts |
| `CreatedAtUtc` | `timestamptz` | From `AuditableEntity` / clock |
| `StartedAtUtc` | `timestamptz` | When processing started |
| `CompletedAtUtc` | `timestamptz` | When completed or failed |

FK choices for the new table:

- `RequestedByUserId` should be nullable `Guid?` with `ON DELETE SET NULL` so a user hard
  delete does not erase analysis audit records. This differs from the Phase 4
  `DatasetValidationRun.RunByUserId` `Restrict` finding, which was documented as a design
  difference. Phase 5 does not alter Phase 4. If policy requires hard blocks on user
  deletion, use `Restrict`; decide before migration.
- Dataset/version references can use `Restrict` to keep history if an administrator later
  purges datasets. Existing Phase 4 soft delete does not remove dataset rows, so normal
  behavior is unaffected. `ProjectId` uses `Restrict`: project soft delete keeps analysis
  history, and a physical project delete is blocked while analysis runs exist so audit data
  is never cascaded away.
- No FK from per-document results to `dataset_documents`; store snapshot identifiers
  (`DocumentId`, `ExternalId`, `TextHash`) like validation issues do. This keeps results
  valid even if a future hard purge removes documents.

`AnalysisType` values for Phase 5 (add as string-backed enum values; existing values stay):

- `TextNormalization`
- `Tokenization`
- `TextStatistics`
- `TextPreprocessing` (combined normalization + tokenization + statistics for a batch or
  version run; the default for version runs)

Status naming reuses the existing `AnalysisStatus` values if the new model shares the enum.
`Pending -> Processing -> Completed | Failed`; a failed run records `ErrorCode` and
`ErrorMessage`. No `Cancelled` in the initial scope unless added with a cancel endpoint.

### 7.2 Per-document results

Add `analysis_document_results` (or `analysis_run_documents`) for per-document status and
summaries:

- `Id` (uuid), `AnalysisRunId` (FK cascade), `DatasetDocumentId` (uuid, snapshot),
  `ExternalId` (nullable, snapshot), `TextHash` (snapshot), `DocumentOrder` (int).
- `Status` (`Completed` or `Failed`), `ErrorCode`, `ErrorMessage`.
- Summary columns or `ResultSummary` jsonb: raw/normalized character counts, token count,
  unique word count, sentence count, top words (bounded), token type counts.
- Explicitly do **not** store full normalized text or full token arrays for all documents
  in Phase 5. That would duplicate the corpus and create large rows. If needed, a later
  phase can add an export or on-demand endpoint. Single-text endpoints return full
  normalized text and tokens synchronously.
- Unique index on (`AnalysisRunId`, `DatasetDocumentId`) and index on
  (`AnalysisRunId`, `DocumentOrder`) for paginated results.

### 7.3 Synchronous versus asynchronous execution

| Operation | Mode | Reason |
|---|---|---|
| Single-text normalize / tokenize / statistics | Synchronous | Small bounded input, low latency, < HTTP timeout. |
| Small text batch (`process`, max 50 short texts or approved limit) | Synchronous | Bounded response size and latency, no persistence. |
| Analysis run for a Published DatasetVersion | Asynchronous | A version can contain many documents and exceed HTTP timeouts. Durable state gives retry safety and progress. |
| Retrieving run status and paginated results | Synchronous read | Database read only. |

For the initial product, the simplest sound architecture is:

- `POST .../analysis-runs` creates a `Pending` row, returns `202 Accepted` with
  `Location: /api/v1/.../analysis-runs/{runId}` and a small status body. No HTTP call to
  Python in the create request.
- An in-process ASP.NET Core `BackgroundService` worker polls PostgreSQL for `Pending` runs
  or expired leases, claims one with `UPDATE ... RETURNING` / `SELECT ... FOR UPDATE SKIP
  LOCKED`, sets `Processing`, `LockedBy`, `LockedUntilUtc`, and processes the run.
- The worker reads published documents in chunks, calls Python `process` with the stored
  config snapshot, validates the result, writes per-document results and updates
  `ProcessedCount` and the lease, then marks `Completed` and stores `OutputSummary`.
- On transient failure it retries chunks up to a bounded count. On permanent failure it
  marks the run `Failed` with a stable error code; already stored partial results remain
  readable with their status.
- On worker crash, an expired lease lets another worker reclaim the run. Processing chunks
  is idempotent because results are keyed by (`AnalysisRunId`, `DatasetDocumentId`) and
  Python is deterministic. Startup recovery marks stale leases reclaimable.
- No Redis queue, no broker, no Celery. PostgreSQL is already durable and transactional.
  `SKIP LOCKED` makes this safe for more than one API instance later. A single worker
  container/instance is enough at first.

When background processing becomes necessary for other features: when work is long, retry
must survive process restarts, or when multiple users submit large jobs concurrently.
Dataset-version analysis already meets the first condition, so it is async from the start.
If throughput later grows, add a separate worker process (same .NET worker or a dedicated
worker container) or a broker only after measuring the need.

### 7.4 Reproducibility when the pipeline changes

- Every result records `pipelineVersion`, `configurationSnapshot`, `configurationHash`,
  `summarySchemaVersion` and the input snapshot identity (`DatasetVersionId`,
  `ContentRevision`, per-document `TextHash`).
- Never change semantics under an existing `pipelineVersion`. Any change to rules, defaults,
  tokenizer adapter, regex or sentence splitter increments the pipeline version (semantic
  versioning: patch for bug fix that changes output? Any output change is at least a minor
  version, documented in the Python repo).
- Re-running with a new pipeline creates a new `AnalysisRun`; old runs stay immutable and
  readable. Do not update old results in place.
- The worker sends the stored config, not current defaults, and Python validates it against
  the pipeline version. If a stored config uses an option removed in a newer version, the
  request fails clearly instead of guessing. This is why Python must accept explicit
  configs and why old pipeline behavior should be tested with saved fixtures.
- Store Python service version and the chosen tokenizer/library versions in the run's
  metadata (for example `serviceVersion` inside `ConfigurationSnapshot` or a separate
  column) so a result can be traced to the exact stack.
- Published version immutability guarantees that the input documents do not change. The
  worker compares `InputCount` and each document's `TextHash` to the snapshot. A mismatch
  marks the run `Failed` with a data-integrity error instead of silently producing mixed
  results.

### 7.5 Authorization for analysis

- Creating an analysis run on a Published version: project `Owner`, `Collaborator` and
  `Administrator`, matching dataset write roles for a new project record. The project must
  not be soft-deleted. The version must be `Published`, not `Draft` or
  `Discarded`. Project status policy (implemented in `DatasetAccessRules.CanCreateAnalysisInProjectStatus`
  and enforced by `DatasetAuthorization.EnsureProjectAllowsAnalysis`): `Draft`, `Active`,
  `ChangesRequested` and `Archived` permit creation; `UnderReview` and `Approved` return 409
  because project writes are frozen during review; a soft-deleted project returns 404.
  `Archived` is allowed because analysis of a Published version is read-only with respect
  to dataset content, matching the Phase 5 proposal.
- Reading run status and results: all roles that can read the Published version (`Owner`,
  `Collaborator`, project `Reviewer`, `Viewer`, `Administrator`). Global `Reviewer` without
  project membership returns 403. Draft/Discarded versions are never valid targets or
  readable through analysis routes.
- `includeDeleted` is not added to analysis routes in Phase 5. No admin deleted-analysis
  audit in the initial scope.
- Direct stateless text endpoints (normalize/tokenize/statistics) require an authenticated
  active user; they do not touch project data. Rate limiting applies. Whether global
  `Reviewer` accounts may use them is an open decision; default all authenticated accounts.
- The public API must never expose the internal service route or the service API key.

### 7.6 Milestone 5.4 implementation record

**Lifecycle.** `AnalysisRun` uses the existing shared `AnalysisStatus` values
`Pending -> Processing -> Completed | Failed`. Terminal states reject every transition, so a
completed or failed run cannot return to `Pending` or `Processing`. `AttemptCount` increments
on every claim or expired-lease reclaim, while `StartedAtUtc` keeps the time of the first
claim and is cleared only when a cancellation releases the lease back to `Pending`.
`LeaseGeneration` is a database-backed monotonic fencing token that also increments on every
claim or reclaim inside the row-locking transaction; it is the authoritative owner token,
not the configurable `WorkerId`.
`Completed` stores `OutputSummary`, `SummarySchemaVersion`, `PipelineVersion`,
`ServiceVersion` and `CompletedAtUtc`; `Failed` stores `ErrorCode`, `ErrorMessage` and
`FailedAtUtc`. `RequestedByUserId` is nullable with `ON DELETE SET NULL`; `DatasetId`,
`DatasetVersionId` and `ProjectId` use `ON DELETE RESTRICT` to preserve run history and
block physical project deletes while runs exist; project soft delete keeps run rows in the
database for audit and blocks new runs (analysis routes return 404 for deleted projects per
Section 7.5). No document text is copied into run metadata.

**Persistence.** Migrations `20261226181152_AddAnalysisRuns`,
`20261226192629_AddAnalysisRunSnapshotsAndMetadata` and
`20261228195349_AddAnalysisRunLeaseGeneration` add the tables, columns, indexes and foreign
keys; the second migration also changes the project FK to `Restrict`, adds the input
snapshot table, and creates the unique result-order index only after a PostgreSQL `DO` block
stops with an actionable exception when duplicate legacy (`AnalysisRunId`, `DocumentOrder`)
rows exist. The migration never deletes results. The EF model snapshot check reports no
pending changes. Legacy Pending or Processing runs without snapshot rows are reconstructed
from the immutable Published dataset version, verified against the version revision and any
stored results, and backfilled atomically under the active lease, or fail closed with
`analysis.legacy_snapshot_unavailable`. Legacy Completed and Failed runs stay queryable and
are never claimed. `analysis_runs` stores the canonical request configuration in
`ConfigurationSnapshot` (`jsonb`) and the lower-case SHA-256 of the canonical JSON in
`ConfigurationHash` (`varchar(64)`). PostgreSQL `jsonb` may reorder keys and add spacing, so
the stored hash is the hash of the original canonical JSON and is never recomputed from
the `jsonb` text; the worker strictly validates the snapshot shape and verifies the hash
before use. Persisted processing metadata columns are `PipelineVersion`, `ServiceVersion`,
`PythonConfigurationHash`, `TokenizerImplementation`, `TokenizerVersion` and
`TokenizerAdapterVersion`; they are all-or-none and never change once recorded.
`analysis_run_inputs` stores the immutable input snapshot at creation: composite key
(`AnalysisRunId`, `DocumentOrder`), unique (`AnalysisRunId`, `DatasetDocumentId`),
`DatasetDocumentId`, lower-case `TextHash` and cascade FK to `analysis_runs`.
`analysis_document_results` has unique indexes on (`AnalysisRunId`, `DatasetDocumentId`)
and (`AnalysisRunId`, `DocumentOrder`), a cascade FK to `analysis_runs`, and no FK to
`dataset_documents`; each row stores snapshot `DatasetDocumentId`, `ExternalId`, `TextHash`,
statistics columns and a safe error code and message. Partial unique index
`IX_analysis_runs_ActiveVersionConfiguration` on (`DatasetVersionId`, `AnalysisType`,
`ConfigurationHash`) with filter `"Status" IN ('Pending', 'Processing')` enforces one active
run per version and configuration at the database level; `AddAsync` maps only this named
constraint to a 409 conflict.

**Worker and lease.** `AnalysisRunWorker` is an in-process `BackgroundService` controlled by
the `AnalysisWorker` section: `Enabled`, `PollIntervalMilliseconds` (1000), `LeaseSeconds`
(180), `ChunkSize` (20) and optional `WorkerId`. The host validates `LeaseSeconds >
AiService:ProcessingTimeoutSeconds + 5` at startup when the worker is enabled; a single
AI call (including retries, which share one processing deadline) must finish inside the
lease or another worker could reclaim a live run. It polls for `Pending` runs or
`Processing` runs whose `LockedUntilUtc` is null (legacy or corrupt lease) or has expired. `TryClaimNextAsync` uses a short
transaction, PostgreSQL `clock_timestamp()` and `SELECT ... FOR UPDATE SKIP LOCKED` with
`ORDER BY CreatedAtUtc, Id`, then sets `Processing`, `LockedBy`, `LockedUntilUtc`,
`StartedAtUtc`, increments `AttemptCount` and increments `LeaseGeneration`, then returns the
claimed run with its new fencing token. Every lease-sensitive mutation
(`BackfillInputSnapshotAsync`, `SaveDocumentResultAsync`, `RecordPipelineMetadataAsync`,
`CompleteAsync`, `FailAsync`, `ReleaseLeaseAsync`) receives the claimed token and runs in
one short transaction that first locks the `analysis_runs` row with `FOR UPDATE` under the
predicate `Status = Processing`, matching `LockedBy`, `LockedUntilUtc > clock_timestamp()`
and `LeaseGeneration = token`, then mutates the row. A stale or expired worker, including a
worker that shares the same configured `WorkerId` but holds an old token, gets `null`/`false`
and cannot overwrite results, metadata, completion, failure or another worker's lease.
Result upsert, authoritative count recomputation and lease renewal share
one transaction; row lock order is always `analysis_runs` first. Multiple workers cannot
claim the same row. The processor reads documents page by page, calls single-document
`IPersianNlpClient.ProcessAsync`, and validates the full input snapshot (version status,
`ContentRevision`, document count, identity order and hashes) before processing, before each
document, and before completion (also revalidated inside the completion transaction). No
database transaction stays open during an HTTP call. `SaveDocumentResultAsync` rejects a
result whose `AnalysisRunId` differs from the requested run with
`AnalysisIntegrityException`. Processing is resumable: valid Completed
results are verified against the snapshot and skipped without another NLP call, so a
reclaimed worker processes only missing or Failed documents and a later transient failure
never downgrades a valid Completed result. On the first successful response all six
processing metadata fields are recorded durably; later responses and reclaimed attempts
validate against the persisted metadata. Statistics are validated against the returned
`normalizedText`, `originalText` and token list (code-point/UTF-8 counts, whitespace, line,
ZWNJ, digit, per-type, unique and average word-length values) before persistence. A partially persisted metadata state fails safely
with `analysis.invalid_metadata` instead of skipping validation. Cancellation catches
`OperationCanceledException`, releases the lease back to `Pending` only while the lease is
still active (keeping metadata and stored results) and rethrows so graceful shutdown does
not mark the run failed. No Redis, broker or Python change is involved.

**Failures and recovery.** Stable codes are `analysis.invalid_configuration`,
`analysis.invalid_metadata`, `analysis.input_changed`, `analysis.legacy_snapshot_unavailable`,
`analysis.contract_mismatch`,
`analysis.result_integrity_failed`, `analysis.external_service_failed`,
`analysis.document_processing_failed` and `analysis.processing_failed`. An invalid or
tampered stored configuration fails with `analysis.invalid_configuration`. A genuine input
snapshot mismatch (replacement, reorder, changed hash of any document including
unprocessed ones, missing/additional document or `ContentRevision` mismatch) fails with
`analysis.input_changed`. A pipeline/service/configuration/tokenizer mismatch, applied
normalization difference, response original-text mismatch or invalid or inconsistent
statistics fails with `analysis.contract_mismatch`. A legacy run whose snapshot cannot be
reconstructed safely fails with `analysis.legacy_snapshot_unavailable` (never
`analysis.input_changed`).
Persisted result rows are authoritative: retries may change a document from `Failed` to
`Completed` or the reverse, counts are recomputed from rows in the same transaction, and
`AttemptCount` remains monotonic. Missing, failed or order/hash-mismatched result rows
prevent completion and map to `analysis.result_integrity_failed` (never a generic failure).
An `ExternalServiceException` records the current document as `Failed` with
`analysis.document_processing_failed` and marks the run `Failed` with
`analysis.external_service_failed` and the safe message `The AI service is unavailable.`;
earlier completed document results and persisted metadata remain readable. Any other
unexpected error marks the run `Failed` with `analysis.processing_failed` and `The analysis
could not be completed.`. Error messages never include document text, stack traces, URLs or
secrets. A cancelled lease is released back to `Pending`; a crashed worker leaves a
`Processing` row whose expired lease is reclaimed by the next worker. Result saving is
idempotent: an existing row for the same (`AnalysisRunId`, `DatasetDocumentId`) is updated
in place when it matches the input snapshot, and a source hash mismatch raises
`analysis.input_changed`. Failed runs are terminal; recovery after an AI outage is a new run.

**Result persistence and retrieval.** Per-document rows store only the statistics columns
(raw/normalized character counts and UTF-8 byte counts, line/sentence/token counts, token
type counts, unique token/word counts, average word length and ZWNJ/digit counts), status,
order, snapshot identity and safe error fields. Full normalized text and full token arrays are
not persisted or returned. `OutputSummary` is an aggregate of the persisted rows with schema
version `1.0.0`: `InputCount`, `CompletedDocumentCount`, `FailedDocumentCount`, total raw and
normalized character/byte counts, total lines/sentences/tokens/token-type counts, totals for
ZWNJ and digits, `PipelineVersion`, `ServiceVersion`, `PythonConfigurationHash` (the
configuration hash reported by Python) and tokenizer implementation/version/adapter version.
Unique-word totals across documents and `topWords` are intentionally omitted because summing
per-document uniques is not exact and top words are not persisted in this milestone. Run and
result read routes expose only Published versions: non-Published versions return 404 on
reads and 409 on create (matching Section 8.3), missing runs or runs of another version return
404, and pagination is validated as page >= 1 and pageSize 1..100. Project authorization
requires Owner/Collaborator/Admin for create and Owner/Collaborator/Reviewer/Viewer/Admin for
reads; an authenticated non-member gets 403.

**Authorized deviations and limits.** Routes stay nested under
`/api/v1/projects/{projectId}/datasets/{datasetId}/versions/{versionNumber}/analysis-runs`
from Section 8.2; no `/api/v1/analyses` alias was added. Only `TextPreprocessing` is accepted
for version runs (`analysisType` may be omitted and defaults to it; other values return 400).
The worker calls single-document `ProcessAsync` because Phase 5.3 exposed no batch route and
Python was out of scope; bounded paging still limits memory. There is no in-worker retry
loop beyond lease reclaim after a crash; a provider error fails the run and a new run retries.
The approved design listed transient chunk retries and top words; both were deliberately not
implemented to avoid changing Python contracts or inventing metrics. No cancel endpoint,
deleted-analysis audit, export, broker, Redis queue or frontend was added. Local tests use
in-memory fakes for the worker and `AnalysisPostgresApiFactory` with
`FakeAnalysisWorkerNlpClient` for API integration; no live Python service is required. The
worker is disabled in the `Testing` environment configuration so existing API tests remain
quiet.

---

## 8. API contracts and examples

### 8.1 Internal Python service routes

Base path `/api/v1` to match the existing `AiServiceClient` path style. These routes are
internal to the Docker network, require the service Bearer key (except health), and are not
published through ASP.NET Core.

| Method | Route | Auth | Purpose |
|---|---|---|---|
| GET | `/health` | none | Liveness, status/version |
| GET | `/ready` | none | Readiness, pipeline load check |
| POST | `/api/v1/normalize` | service Bearer | Normalize one text |
| POST | `/api/v1/tokenize` | service Bearer | Normalize and tokenize one text |
| POST | `/api/v1/statistics` | service Bearer | Normalize and compute statistics |
| POST | `/api/v1/process` | service Bearer | Process a bounded batch of texts (normalize + tokens + stats per item) |
| POST | `/api/v1/analyze` | service Bearer | Keep existing placeholder route for future classification; Phase 5 does not implement classification semantics (return 501 or a documented not-implemented response only if needed; do not change existing behavior silently) |

#### Normalize request/response

Request:

```json
{
  "text": "كتاب هاي من ۱۲۳ تا است. می‌رود https://example.org/a?x=1",
  "options": {
    "whitespaceMode": "collapse",
    "digitPolicy": "preserve",
    "removeDiacritics": false,
    "removeTatweel": false,
    "removePunctuation": false,
    "removeStopWords": false,
    "lowercaseEnglish": false
  }
}
```

Response:

```json
{
  "originalText": "كتاب هاي من ۱۲۳ تا است. می‌رود https://example.org/a?x=1",
  "normalizedText": "کتاب های من ۱۲۳ تا است. می‌رود https://example.org/a?x=1",
  "pipelineVersion": "persian_standard-1.0.0",
  "serviceVersion": "0.1.0",
  "configurationHash": "0f5f...c9",
  "appliedSteps": ["unicode_nfc", "arabic_yeh_kaf_map", "whitespace_collapse"]
}
```

The example is illustrative; the golden tests define the exact expected strings. The
response always includes `originalText` or a hash? For single-text API, returning both is
fine. For batch, do not echo full original text; use item IDs.

#### Tokenize request/response

Request adds:

```json
{
  "text": "می‌رود به خانه.",
  "options": { "whitespaceMode": "collapse", "digitPolicy": "preserve" },
  "tokenization": {
    "mode": "word",
    "splitPunctuation": true,
    "includeOffsets": true
  }
}
```

Response:

```json
{
  "normalizedText": "می‌رود به خانه.",
  "pipelineVersion": "persian_standard-1.0.0",
  "tokens": [
    { "index": 0, "text": "می‌رود", "type": "word", "start": 0, "end": 5 },
    { "index": 1, "text": "به", "type": "word", "start": 6, "end": 8 },
    { "index": 2, "text": "خانه", "type": "word", "start": 9, "end": 13 },
    { "index": 3, "text": ".", "type": "punctuation", "start": 13, "end": 14 }
  ]
}
```

#### Statistics request/response

```json
{
  "text": "می‌رود به خانه.",
  "options": { "whitespaceMode": "collapse" },
  "includeTopWords": true,
  "topWordsLimit": 20
}
```

```json
{
  "normalizedText": "می‌رود به خانه.",
  "statistics": {
    "rawCharacterCount": 14,
    "rawUtf8ByteCount": 26,
    "normalizedCharacterCount": 14,
    "normalizedUtf8ByteCount": 26,
    "lineCount": 1,
    "sentenceCount": 1,
    "tokenCount": 4,
    "wordTokenCount": 3,
    "punctuationTokenCount": 1,
    "numberTokenCount": 0,
    "urlTokenCount": 0,
    "emailTokenCount": 0,
    "symbolTokenCount": 0,
    "uniqueWordCount": 3,
    "zwnjCount": 1,
    "digitCount": 0,
    "topWords": [
      { "text": "می‌رود", "count": 1 },
      { "text": "به", "count": 1 },
      { "text": "خانه", "count": 1 }
    ]
  },
  "pipelineVersion": "persian_standard-1.0.0"
}
```

Counts in examples are illustrative and must be fixed by tests (code points vs UTF-16).

#### Batch process request/response

```json
{
  "analysisRunId": "2f5b...",
  "pipelineVersion": "persian_standard-1.0.0",
  "options": { "digitPolicy": "preserve", "whitespaceMode": "collapse" },
  "items": [
    { "id": "d1...", "text": "متن اول", "textHash": "..." },
    { "id": "d2...", "text": "متن دوم", "textHash": "..." }
  ]
}
```

```json
{
  "contractVersion": 1,
  "serviceVersion": "0.1.0",
  "pipelineVersion": "persian_standard-1.0.0",
  "configurationHash": "...",
  "results": [
    {
      "id": "d1...",
      "status": "completed",
      "textHash": "...",
      "normalizedLength": 7,
      "tokenCount": 2,
      "wordTokenCount": 2,
      "uniqueWordCount": 2,
      "sentenceCount": 1,
      "normalizedCharacterCount": 7,
      "rawCharacterCount": 7,
      "topWords": []
    }
  ],
  "processedCount": 2,
  "failedCount": 0
}
```

Batch endpoint limits: max 100 items, max 1,000,000 total characters by default, configurable
by environment. If a version exceeds chunk limits, ASP.NET sends multiple chunks with the
same config and run ID. Results are keyed by item ID.

### 8.2 Public ASP.NET Core routes

All routes are under `/api/v1` and require a bearer JWT. Direct text routes are stateless
and do not require project membership; analysis-run routes use dataset authorization.
OpenAPI/Swagger must document tags, summaries, descriptions, request schemas, response
codes and Bearer security, matching Phase 1-4 conventions.

Direct text routes:

| Method | Route | Auth | Response |
|---|---|---|---|
| POST | `/api/v1/text/normalize` | bearer | normalized text + pipeline metadata (200) |
| POST | `/api/v1/text/tokenize` | bearer | normalized text + tokens + pipeline metadata (200) |
| POST | `/api/v1/text/statistics` | bearer | normalized text + statistics (200) |
| POST | `/api/v1/text/process` | bearer | bounded batch results (200) |

Analysis routes for a Published version:

| Method | Route | Auth / state | Response |
|---|---|---|---|
| POST | `/api/v1/projects/{projectId}/datasets/{datasetId}/versions/{versionNumber}/analysis-runs` | Admin, Owner, Collaborator; version `Published` (recommended) | `AnalysisRunDto` (202) with `Location` |
| GET | `/api/v1/projects/{projectId}/datasets/{datasetId}/versions/{versionNumber}/analysis-runs` | Admin or project member; Published only | `PagedResult<AnalysisRunSummaryDto>` |
| GET | `/api/v1/projects/{projectId}/datasets/{datasetId}/versions/{versionNumber}/analysis-runs/{runId}` | Admin or project member; Published only | `AnalysisRunDto` |
| GET | `/api/v1/projects/{projectId}/datasets/{datasetId}/versions/{versionNumber}/analysis-runs/{runId}/results` | Admin or project member; Published only | `PagedResult<AnalysisDocumentResultDto>` |

Version identifier note: Phase 4 routes use integer `versionNumber`, and resources use
`runId`/`documentId` GUIDs. The public analysis routes above follow the same nested pattern
for consistency. A short route using `analysisRunId` is possible later; do not add aliases
in Phase 5 unless approved.

Direct normalize request example:

```json
{
  "text": "كتاب هاي من ۱۲۳ تا است.",
  "options": {
    "digitPolicy": "preserve",
    "whitespaceMode": "collapse",
    "removeDiacritics": false
  }
}
```

Response example:

```json
{
  "originalText": "كتاب هاي من ۱۲۳ تا است.",
  "normalizedText": "کتاب های من ۱۲۳ تا است.",
  "pipelineVersion": "persian_standard-1.0.0",
  "serviceVersion": "0.1.0",
  "configurationHash": "..."
}
```

Create analysis run request example:

```json
{
  "analysisType": "TextPreprocessing",
  "options": {
    "digitPolicy": "preserve",
    "removeDiacritics": false,
    "whitespaceMode": "collapse"
  }
}
```

Create response (202):

```json
{
  "id": "8a1c...",
  "projectId": "1111...",
  "datasetId": "2222...",
  "datasetVersionId": "3333...",
  "datasetVersionNumber": 2,
  "contentRevision": 4,
  "analysisType": "TextPreprocessing",
  "pipelineVersion": "persian_standard-1.0.0",
  "configurationHash": "...",
  "status": "Pending",
  "inputCount": 1200,
  "processedCount": 0,
  "failedCount": 0,
  "outputSummary": null,
  "errorCode": null,
  "errorMessage": null,
  "createdAtUtc": "2026-12-24T10:00:00Z",
  "startedAtUtc": null,
  "completedAtUtc": null
}
```

Get status response (Completed):

```json
{
  "id": "8a1c...",
  "status": "Completed",
  "pipelineVersion": "persian_standard-1.0.0",
  "configurationHash": "...",
  "inputCount": 1200,
  "processedCount": 1200,
  "failedCount": 0,
  "outputSummary": {
    "schemaVersion": "1.0.0",
    "documentCount": 1200,
    "totalRawCharacters": 4500000,
    "totalNormalizedCharacters": 4498000,
    "totalTokens": 710000,
    "totalWords": 640000,
    "totalZwnj": 52000,
    "uniqueWordCountApprox": 98000,
    "topWords": [
      { "text": "ایران", "count": 3100 }
    ]
  },
  "startedAtUtc": "2026-12-24T10:00:02Z",
  "completedAtUtc": "2026-12-24T10:01:15Z"
}
```

Results response:

```json
{
  "items": [
    {
      "documentId": "d1...",
      "externalId": "doc-001",
      "textHash": "...",
      "status": "Completed",
      "rawCharacterCount": 1200,
      "normalizedCharacterCount": 1195,
      "tokenCount": 210,
      "wordTokenCount": 190,
      "uniqueWordCount": 150,
      "sentenceCount": 8,
      "zwnjCount": 20,
      "errorCode": null
    }
  ],
  "page": 1,
  "pageSize": 20,
  "totalCount": 1200,
  "totalPages": 60
}
```

`outputSummary` is an aggregate; avoid claiming exact global unique-word count without an
exact set implementation. The example field should be named clearly (for example
`uniqueWordCountAcrossDocuments` only if the worker computes it exactly; otherwise omit it
or store bounded approximations). Decide exact summary fields in Milestone 5.4 and keep
`summarySchemaVersion`.

### 8.3 Status codes and validation

- 200 for successful reads and direct processing.
- 201 only if a resource is created synchronously; analysis run create uses 202.
- 400 for invalid text/options/pagination.
- 401/403 for auth and authorization, using the existing JSON error contract.
- 404 for missing project, dataset, version or run, or non-Published version on read.
- 409 for creating a run on a non-Published version or missing documents.
- 429 rate limit; 502 AI service failure; 503 health/readiness failure.

Do not create a public endpoint that accepts an arbitrary document bypassing dataset
authorization for analysis runs; direct text endpoints are explicitly stateless utilities.

---

## 9. Security considerations

1. **Network isolation.** Python is an internal service on the private Docker network. It
   has no public host port in production. In development, optionally bind `127.0.0.1:8000`
   only; never `0.0.0.0` on public interfaces. ASP.NET Core calls it with a service key.
2. **Service authentication.** Shared `AI_SERVICE_API_KEY` in env/secrets; constant-time
   compare in Python; Bearer header from `AiServiceOptions.ApiKey`. Never log the key.
   Missing key outside Development fails startup. Rotation procedure: set a short overlap
   with two accepted keys if needed, then remove the old key. Initial scope can use one key
   and a planned restart window.
3. **No database credentials in Python.** No Npgsql connection string, no PostgreSQL driver,
   no user/project tables. Python cannot read unrelated datasets or bypass authorization.
4. **No end-user identity or data leaks.** Do not forward user JWTs, emails, names, storage
   paths or keys. Send only document IDs/hashes and text required for processing. Python
   never returns file paths or secrets.
5. **Content logging.** Never log text bodies. Log lengths, hashes, IDs and error codes.
   Error messages returned to users must not include raw text, internal URLs or Python
   stack traces.
6. **Resource limits.** Enforce max text length, batch item count, total characters, request
   body size and timeouts on both sides. Rate limit public routes with existing ASP.NET
   Core limiter. Prevent one caller from blocking the worker; process runs in chunks and
   keep leases bounded.
7. **Input validation.** Pydantic `extra="forbid"`, enum options, finite limits, no regular
   expressions with catastrophic backtracking on untrusted long text (use linear/regex with
   tests and input bounds). URLs are strings only; no requests, DNS lookup or SSRF.
8. **Dependency security.** Pin Python packages with a lock file, use slim official base
   images, run as non-root, scan images in CI if available, rebuild regularly. Avoid
   unpinned model/resource downloads at runtime; bundle approved static resources in the
   image and record versions.
9. **Docker hardening.** Read-only root filesystem where practical, no Docker socket, no
   extra Linux capabilities, no privileged mode, tmpfs for Python temp if needed. Separate
   network from public ingress. Do not expose FastAPI docs in production.
10. **Data retention and deletion.** Analysis results contain counts and bounded aggregates,
    not full normalized text or token lists in Phase 5. Soft-deleted projects/datasets keep
    history per Phase 4 rules. `analysis_runs.ProjectId` uses `ON DELETE RESTRICT`, so a
    physical project delete fails while analysis runs exist; delete analysis runs explicitly
    in a future purge policy before purging a project. A future purge policy must also
    delete analysis runs, input snapshots, results and metadata (cascade from `analysis_runs`
    removes snapshots and results). Document this before implementation.
11. **Reproducibility as integrity.** Configuration snapshot, hashes and input `TextHash`
    checks protect against silent mixed-version results. A manipulated or stale config is a
    400/409, not a silent fallback.
12. **Error contract consistency.** Public errors use the existing `ApiResponse` contract
    and stable `ErrorCodes`. Python internal error shapes never leak directly to public
    clients.

---

## 10. Testing and evaluation strategy

### 10.1 Python unit tests

- Golden normalization fixtures: Persian and Arabic letter variants (including `ي`/`ی`,
  `ك`/`ک`), ZWNJ in words, repeated ZWNJ, ZWNJ next to spaces and punctuation, tatweel,
  harakat/diacritics, Persian/Arabic/ASCII digits, Arabic punctuation, quotes/dashes,
  CRLF/LF, multiple spaces/tabs/blank lines, leading/trailing spaces, URLs, emails,
  mentions, hashtags, emoji, mixed English/Persian, numbers with separators, empty and
  whitespace-only inputs, maximum length.
- Each rule has table-driven tests for:
  - exact output;
  - idempotence under the same config;
  - determinism across repeated runs;
  - preserved raw text;
  - config validation rejects unknown values/fields.
- Tokenizer tests: word tokens, punctuation split, ZWNJ word-internal handling, URLs and
  emails as single tokens, offsets (code points for Python), sentence boundaries,
  abbreviations/decimals, empty input, very long tokens.
- Statistics tests: counts match raw/normalized text, UTF-8 byte counts, token type counts,
  ZWNJ and digit counts, top-words bounds, no unbounded output.
- Pipeline metadata tests: `pipelineVersion` and `configurationHash` stable for same
  config, change when config changes (canonical JSON ordering).
- Regression tests: every bug found becomes a fixture; changing behavior requires a
  pipeline version bump and fixture update in a reviewable commit.

### 10.2 Python API tests

- Test `/health`, `/ready` (200/503), auth (missing/wrong/valid key), limits (too large,
  too many items, invalid options), error shape, correlation ID propagation.
- Test every route with Persian UTF-8 text and check JSON round trip.
- Test batch partial item failure behavior if supported (define whether one invalid item
  fails the whole request or returns per-item failures; recommended: invalid item returns
  per-item failure, request-level invalid schema returns 422).
- Contract fixtures under `services/ai-service/fixtures/contract_examples.json`; Python
  tests assert schema compatibility against them.

### 10.3 .NET unit tests

- Application handlers: authorization matrix for direct text and analysis routes, published
  version check, create run state, status transitions, retry/claim behavior with a fake
  repository and fake `IPersianNlpClient`.
- Validators: options, pagination, text length, analysis type.
- Infrastructure client tests with a custom `HttpMessageHandler`: request path/header/body,
  correlation ID forwarding, no user Authorization leak, contract version check, timeout,
  retry only on safe statuses/errors, no retry on 400/401/403/422, error mapping to
  `ExternalServiceException`, health response parsing, JSON camelCase and Persian UTF-8.
- Worker tests: claim with lease, chunking, idempotent result upsert, crash recovery,
  permanent vs transient failure, no open transaction during HTTP call.

### 10.4 .NET PostgreSQL integration tests

- Analysis persistence: migration applies, FKs/indexes work, unique constraints,
  configuration snapshot round trip, status transitions, result paging.
- Authorization matrix across Admin, Owner, Collaborator, project Reviewer, Viewer, global
  non-member Reviewer and Researcher for create/list/get/results routes, plus Draft,
  Discarded, Published, soft-deleted and missing resources.
- Worker integration with a stub Python HTTP server or test `HttpMessageHandler` injected
  through the test host. Verify a run completes, result counts match documents, failure
  marks the run Failed and preserves a stable error code, retry does not duplicate results.
- Published input integrity: mismatch in document count/hash produces a failed run.
- Keep all existing 344 unit and 92 PostgreSQL integration tests green.

### 10.5 Cross-service contract and end-to-end tests

- Shared JSON fixtures under `docs/` or `contracts/phase5/` as examples. Both Python and
  .NET tests validate their own side against the same fixtures (without a shared runtime).
- CI (or local verification script) starts Python service in Docker or locally and runs a
  smoke test from ASP.NET test host using a configured base URL. Do not require Docker for
  normal unit tests; keep it optional until CI is approved.
- Verify `/health` and `/ready` from Compose and the API `/api/v1/health/ai` route.
- Verify no text appears in logs from both services.

### 10.6 Evaluation plan

Models and accuracy are not part of this rule-based phase. Evaluate quality as:

1. **Golden coverage:** at least one fixture per rule and cross-rule interaction; Persian
   research text samples approved by the user (no personal data).
2. **Invariants:** raw text preserved, normalized output valid UTF-8, idempotence,
   determinism, stable hashes, input/output counts consistent.
3. **Differential check:** for M5.2 only, compare Hazm tokenizer (and optionally Parsivar
   normalization) on the golden set to report differences and confirm the chosen tokenizer
   adapter. Differences are documented, not automatically accepted.
4. **Performance baseline:** measure characters per second and memory on a representative
   batch of documents on the development machine, record the environment and results.
   This is a baseline, not a claimed speedup. Set timeouts and chunk sizes from measurement.
5. **Failure behavior:** invalid config, max length, AI down, timeout, partial batch and
   worker restart.

---

## 11. Docker deployment design

### 11.1 Compose change (proposed, not implemented)

Add an `ai-service` service to `docker-compose.yml`:

```yaml
ai-service:
  build:
    context: ./services/ai-service
    dockerfile: Dockerfile
  container_name: zabanlab-ai
  environment:
    AI_SERVICE_API_KEY: ${AI_SERVICE_API_KEY:-}
    LOG_LEVEL: ${AI_LOG_LEVEL:-INFO}
    MAX_TEXT_LENGTH: ${AI_MAX_TEXT_LENGTH:-100000}
    MAX_BATCH_ITEMS: ${AI_MAX_BATCH_ITEMS:-100}
    MAX_BATCH_CHARACTERS: ${AI_MAX_BATCH_CHARACTERS:-1000000}
  expose:
    - "8000"
  healthcheck:
    test: ["CMD", "python", "-c", "import urllib.request; urllib.request.urlopen('http://127.0.0.1:8000/health')"]
    interval: 10s
    timeout: 5s
    retries: 5
  restart: unless-stopped
```

- No `ports` mapping to the host in production. For development, an optional
  `127.0.0.1:8000:8000` override or separate dev compose file may be used; never expose
  publicly.
- API already has `AiService__BaseUrl=http://ai-service:8000`; add
  `AiService__ApiKey: ${AI_SERVICE_API_KEY}` (or use a shared secret setting). Keep the API
  start independent of AI readiness; optionally add `ai-service` to `depends_on` with
  `service_started` (not `service_healthy`) if ordering is desired.
- Do not add PostgreSQL credentials or database host to the AI container.
- Put `services/ai-service` files in `.dockerignore` exceptions as needed; keep the AI
  image context small and do not copy `.git`, tests, or local virtualenvs.

### 11.2 Python Dockerfile

- Base: `python:3.12-slim` pinned digest at implementation time.
- Install `uv` in a builder stage; copy `pyproject.toml` and `uv.lock`; run `uv sync
  --frozen --no-dev` into a virtualenv; copy `app` and `resources`; run as a non-root user
  (for example `app` user, UID 10001).
- `CMD ["uvicorn", "app.main:app", "--host", "0.0.0.0", "--port", "8000", "--workers", "1"]`
  (inside the container `0.0.0.0` is required; the Compose network isolates it; do not
  publish it publicly).
- No shell access required at runtime. Read-only root filesystem with a temporary volume
  only if FastAPI/Python needs cache/temp files; test this at implementation.
- Health check uses Python stdlib; no curl dependency needed.
- No models download at startup; all static resources are in the image and recorded in the
  service version metadata.

### 11.3 Environment variables and secrets

`.env.example` additions (proposed):

```
AI_SERVICE_API_KEY=replace_with_a_long_random_secret
AI_LOG_LEVEL=INFO
AI_MAX_TEXT_LENGTH=100000
AI_MAX_BATCH_ITEMS=100
AI_MAX_BATCH_CHARACTERS=1000000
```

ASP.NET Core continues to use `AiService__BaseUrl`, `AiService__TimeoutSeconds`,
`AiService__ApiKey`. Add `AiService__ProcessingTimeoutSeconds` if the separate timeout is
approved. Do not commit real keys. Document local run commands in
`docs/development.md` and `services/ai-service/README.md` in Milestone 5.1/5.5.

### 11.4 Later scaling

- Stateless Python service can run multiple replicas behind the Compose service name.
- If a single host is not enough, run a dedicated .NET worker container with the same
  image and `--worker` mode or a separate worker project only after measuring need. Do not
  split into microservices now.

---

## 12. Milestone roadmap

Each milestone is independently reviewable, builds on the last and gets one focused commit
(or a small reviewable set of commits with a milestone boundary). Do not start the next
milestone without user review. Each milestone must preserve all Phase 1-4 behavior and
tests.

### Milestone 5.1 - Python AI Service Foundation

**Scope**
- Create `services/ai-service` with FastAPI app, config/settings, structured logging,
  internal Bearer auth dependency, error handling, health `/health`, readiness `/ready`.
- Add dependency management files, Dockerfile, README, `.dockerignore`.
- Add test skeleton with pytest and health/auth tests.
- Keep `POST /api/v1/analyze` as a clearly documented placeholder if the existing contract
  needs it; do not implement classification.

**Expected files/modules**
- `services/ai-service/pyproject.toml`, `uv.lock`, `.python-version`, `Dockerfile`,
  `.dockerignore`, `.env.example`, `README.md`
- `services/ai-service/app/main.py`, `app/core/` (config, logging, correlation, errors),
  `app/api/` (deps, errors, routes/health.py, v1/router.py), `app/schemas/common.py`,
  `app/nlp/__init__.py`
- `services/ai-service/tests/`
- root `.gitignore` additions for Python virtualenv and cache files.

**Dependencies**
- None on other milestones. Requires user approval of Python version, uv, and base image.

**Tests**
- pytest health, readiness, auth, error shape; Docker build smoke test (manual/local if
  Docker is available); no .NET tests changed yet.

**Acceptance criteria**
- Service starts locally and in Docker with no database connection.
- `/health` returns 200 and `version`; `/ready` returns 200 when pipeline placeholder loads
  and 503 on forced failure; protected routes reject missing/wrong key; logs are JSON and
  contain no secrets; `docker build` succeeds; no source changes outside new service files
  and approved docs/config.

**Commit boundary**
- One commit: Python service foundation. No .NET integration yet.

**Out of scope**
- Any normalization, tokenization or statistics logic; database tables; public API routes;
  Worker; library selection lock beyond skeleton dependencies.

### Milestone 5.2 - Persian NLP Engine

**Scope**
- Implement `app/nlp` pure engine: config model, normalization rules, ZWNJ/digit/whitespace/
  punctuation/special-token options, character map, tokenizer adapter (Hazm pinned if
  approved) and fallback, sentence splitter, statistics.
- Expose internal `/api/v1/normalize`, `/api/v1/tokenize`, `/api/v1/statistics`,
  `/api/v1/process` with schemas and limits.
- Add `pipelineVersion` and `configurationHash`; create golden fixtures and unit/API tests.
- Verify `originalText` preservation, idempotence, determinism and limits.

**Expected files/modules**
- `services/ai-service/app/nlp/*`, `app/schemas/*`, `app/api/routes/nlp.py`
- `services/ai-service/tests/unit/*`, `tests/api/*`, `fixtures/*`
- `pyproject.toml`/`uv.lock` with pinned Hazm and test dependencies.

**Dependencies**
- Milestone 5.1. User approval of normalization defaults and Hazm usage. Network access at
  build time only for package install; runtime offline.

**Tests**
- Golden normalization/tokenization/statistics tests; idempotence; determinism; config
  validation; API auth/limits; contract fixtures; optional differential comparison script
  with Parsivar/Hazm documented, not shipped as runtime.

**Acceptance criteria**
- All golden fixtures pass; same input/config produces identical output and hash; original
  text is unchanged in storage; no destructive option is on by default beyond the approved
  table; batch limits enforced; no HTTP imports inside `app/nlp`; performance baseline
  recorded on development machine; Python tests all pass.

**Commit boundary**
- One commit for the NLP engine and its internal endpoints/tests (or split engine and
  endpoints into two commits only if review asks). No ASP.NET or database changes.

**Out of scope**
- AnalysisRun, database migration, public API, worker, classification models, asset
  parsing, automatic ZWNJ insertion, stemming/lemmatization, normalization of stored dataset
  documents.

### Milestone 5.3 - ASP.NET Core Integration

**Scope**
- Add `IPersianNlpClient` Application abstraction and request/response DTOs.
- Implement typed `HttpClient` in Infrastructure with service key, correlation ID,
  contract/pipeline version check, timeouts, safe retries and error mapping.
- Add public stateless routes `/api/v1/text/normalize`, `/tokenize`, `/statistics`,
  `/process` with auth, validation, OpenAPI metadata and the existing error contract.
- Add `GET /api/v1/health/ai`.
- Add configuration keys and tests with fake HTTP handlers.

**Expected files/modules**
- `src/ZabanLab.Application/Common/Abstractions/IPersianNlpClient.cs`
- `src/ZabanLab.Application/Common/Models/Ai/...` new DTOs
- `src/ZabanLab.Application/Modules/TextAnalysis/...` handlers/validators for text endpoints
  (or `Modules/TextAnalysis/Texts`)
- `src/ZabanLab.Infrastructure/Services/PersianNlpClient.cs`, DI registration in
  `DependencyInjection.cs`, `AiServiceOptions` extension if approved
- `apps/api/ZabanLab.Api/Endpoints/TextAnalysisEndpoints.cs`, `Program.cs` mapping,
  `HealthEndpoints` AI route
- unit/integration tests; API docs update.

**Dependencies**
- Milestone 5.2 service contract. Existing `AiServiceClient` stays unchanged.

**Tests**
- Client unit tests (headers, correlation, retries, timeouts, error mapping, Persian UTF-8);
  handler/validator tests; API contract/OpenAPI tests; integration tests with stub AI
  handler; health AI route tests; full existing suites remain green.

**Acceptance criteria**
- Authenticated user can call stateless routes and gets normalized/tokenized/statistics
  results; unauthenticated 401; AI down returns 502 with no secret leak; retries do not
  happen on non-idempotent or 4xx errors; correlation ID reaches AI service; OpenAPI shows
  all new routes and Bearer security; `/api/v1/health/ready` behavior unchanged; solution
  builds and all tests pass.

**Commit boundary**
- One commit: .NET client and stateless text integration. No analysis persistence.

**Out of scope**
- AnalysisRun entity/table/worker; data storage of normalized text; changes to datasets or
  publishing; classification endpoints; Docker Compose changes beyond what was agreed in
  5.1.

### Milestone 5.4 - Analysis Management and Persistence

**Scope**
- Add `AnalysisRun` and `AnalysisDocumentResult` domain models, status/type rules and tests.
- Add EF Core configurations, migration `AddAnalysisRuns` (and result table), repositories.
- Implement Application handlers: create run for Published version (auth matrix, validation,
  snapshot config), list runs, get run, list document results.
- Add background worker (hosted service) using PostgreSQL lease/claim with `SKIP LOCKED`,
  chunked calls to Python `process`, per-document result persistence, summary aggregation,
  retry and failure handling.
- Add public analysis-run routes with OpenAPI metadata.
- Add authorization and PostgreSQL integration tests, worker tests with stub AI handler.

**Expected files/modules**
- `src/ZabanLab.Domain/Modules/TextAnalysis/AnalysisRun.cs`,
  `AnalysisDocumentResult.cs`, enums/status updates as approved
- `src/ZabanLab.Infrastructure/Persistence/Configurations/AnalysisRunConfiguration.cs`,
  `AnalysisDocumentResultConfiguration.cs`, migration
  `Persistence/Migrations/<timestamp>_AddAnalysisRuns.cs` (apply only after review)
- repository interfaces in Application, implementations in Infrastructure
- `src/ZabanLab.Application/Modules/TextAnalysis/AnalysisRuns/...` commands/queries
- `apps/api/ZabanLab.Api/Endpoints/AnalysisRunEndpoints.cs`
- `src/ZabanLab.Infrastructure/Services/AnalysisRunWorker.cs` (or Application worker
  abstraction with Infrastructure implementation)
- tests under `tests/ZabanLab.UnitTests` and `tests/ZabanLab.IntegrationTests`.

**Dependencies**
- Milestones 5.2 and 5.3. User approval of schema, FK behavior, authorization and async
  contract. Migration must be reviewed before applying to shared databases.

**Tests**
- Domain invariants; handler auth matrix; DB constraints/indexes; create 202 and status
  transitions; worker completion and failure; chunking, lease expiry, idempotent retry;
  published-only and immutable input checks; result paging; integration with stub AI HTTP;
  all existing tests green.

**Acceptance criteria**
- Creating a run on a Published version returns 202 and creates Pending row; worker
  processes all documents via chunked AI calls and completes with accurate counts; Draft,
  Discarded, missing, non-member and unauthorized callers get correct 403/404/409; AI
  outage/timeout marks run Failed with stable error and recovery possible by new run;
  worker crash/lease expiry recovers without duplicate document rows; config snapshot and
  pipeline version stored; no source document text is modified; migration only adds new
  tables/indexes/constraints and passes model snapshot check.

**Commit boundary**
- One or two commits as agreed: domain/persistence and API/worker. No changes to Phase 4
  schema or domain behavior.

**Out of scope**
- Classification/sentiment/NER, full normalized text storage for every document, result
  export, cancel endpoint, deleted-analysis audit, Redis/broker queue, multi-tenant worker
  UI, frontend.

### Milestone 5.5 - Testing, Evaluation and Documentation

**Scope**
- Complete golden corpus fixtures with Persian research samples approved by user, add
  cross-language contract fixtures, end-to-end smoke script with Docker Compose.
- Run performance baseline and record environment/results; check logs for no text leakage.
- Update README, `docs/architecture/api.md`, `database.md`, `security.md`,
  `project-structure.md`, `overview.md`, `decisions.md` (ADRs for service boundary,
  custom normalization, async PostgreSQL queue), `docs/development.md`,
  `docs/environment-variables.md`, `.env.example`, `docker-compose.yml` if not already
  updated.
- Add final verification report and known gaps.

**Expected files/modules**
- Python and .NET test files/fixtures, `services/ai-service/README.md`, root docs, Compose
  and env example updates, optional ADRs.

**Dependencies**
- Milestones 5.1-5.4. User review of evaluation results and docs.

**Tests**
- Full unit and PostgreSQL integration suites both sides; Python pytest; contract fixtures;
  Compose smoke test if Docker is available; health/readiness checks; log redaction check;
  performance baseline.

**Acceptance criteria**
- All tests pass and existing Phase 1-4 counts are preserved or higher; golden set covers
  every rule and option; documentation matches implemented routes, schema and env vars;
  no real secrets in tracked files; logs contain no document text or keys; performance
  baseline recorded; compose smoke test verified or explicitly reported as not verified.

**Commit boundary**
- One documentation/test commit, or separate test and docs commits if review asks. No
  feature code changes unless a real defect is found and reviewed.

**Out of scope**
- New NLP features or model inference, pipeline behavior changes without a new version,
  deployment to production, push to GitHub unless asked.

---

## 13. Risks and open decisions

| # | Risk or open decision | Current proposal | Impact / what is needed |
|---|---|---|---|
| 1 | Exact normalization defaults (digit target, diacritics, tatweel, ZWNJ, punctuation, Arabic letter map) | **Settled by approval record:** preserve digits, diacritics, Tatweel, ZWNJ, punctuation, URLs, emails, emojis, English and Finglish by default; only NFC, Yeh/Kaf map, whitespace collapse/trim and opt-in independent removals | Defaults are fixed in Section 5.3 and the approval record. Changing any of them needs a new pipeline version. |
| 2 | Hazm tokenizer quality on ZabanLab research text | Pinned Hazm adapter plus custom fallback; evaluate vs Parsivar/rule-based | Run golden/differential evaluation in 5.2 before locking. Any adapter change is part of pipeline version. |
| 3 | Python 3.12 vs 3.13 and Hazm dependency footprint | Python 3.12; verify package metadata at 5.1 | If Hazm is incompatible on the chosen image, use custom tokenizer or a pinned compatible version; record decision. |
| 4 | `AnalysisType` enum extension vs string field | Add new string-backed enum values; existing values unchanged | Changing existing enum names/semantics would break compatibility. Confirm before 5.4 migration. |
| 5 | Public auth for stateless text endpoints | Any authenticated active user; rate limited | If only Researcher/Admin should call, change route policy before 5.3. Does not affect dataset data. |
| 6 | Who can create analysis runs on Published versions | Admin, Owner, Collaborator (matching write roles) | Project Reviewer/Viewer read-only. Confirm before 5.4; also decide whether Archived project/dataset Published versions are analyzable (proposal: yes if not soft-deleted). |
| 7 | Store normalized text/tokens per document? | Store summaries only in Phase 5; full output on direct routes | Storing full text duplicates the corpus. If users need persisted normalized text, add a separate approved design/table. |
| 8 | FK behavior for `AnalysisRun.RequestedByUserId` | Nullable with `SET NULL`, preserving audit, unlike Phase 4 validation's `Restrict` | Confirm policy before migration. No change to Phase 4. |
| 9 | Worker design and multi-instance behavior | PostgreSQL durable queue + hosted worker + `SKIP LOCKED` leases | More DB polling than broker but no new infrastructure. If throughput grows, split worker container or revisit broker after measurement. |
| 10 | AI service API key rotation and production config | Single shared key, env/secrets, fail outside Development if missing | Plan rotation window and secret storage before deployment. Never commit keys. |
| 11 | Output summary exact fields and aggregate unique-word counting | Define versioned summary schema in 5.4; avoid unbounded/unclear exact counts | Confirm required summary fields with product/research review; keep `summarySchemaVersion`. |
| 12 | Large corpus latency/timeouts and chunk sizes | Bounded chunk size/timeout; async runs; no open DB transaction during HTTP | Measure in 5.5 baseline. Tune settings; keep timeouts configurable. |
| 13 | Python runtime resource use and multi-worker process | One Uvicorn worker per container, scale containers | Measure CPU/memory with representative Persian documents; avoid Python threads for CPU work. |
| 14 | Log/PII policy and retention | No text/key logging; no full normalized text persisted | Add purge/retention design in a later phase; Phase 5 inherits Phase 4 retention rules. |
| 15 | Contract drift between .NET and Python | Shared fixtures, explicit contract/pipeline versions, CI smoke check | Add CI later if approved; at minimum run smoke procedure in 5.5 and record result. |
| 16 | Docker availability for verification | Plan Compose smoke test; report clearly if Docker is unavailable | Do not claim Compose verification unless actually run. |
| 17 | Existing `AiServiceClient` `/api/v1/analyze` placeholder | Keep unchanged for future classification; new client for NLP | Avoid breaking Phase 1-4 tests and future classification; do not implement classification in Phase 5. |
| 18 | Documentation consistency after new routes/table | Update docs in 5.5 and per milestone | Keep `api.md`, `database.md`, security, structure and README in sync; no unapproved source edits during design. |

---

## Appendix A - Summary of proposed directory structures

### New Python service

```
services/ai-service/
  pyproject.toml
  uv.lock
  Dockerfile
  .dockerignore
  README.md
  app/
    main.py
    config.py
    logging.py
    api/{deps.py,errors.py,routes/{health.py,nlp.py,analyze.py}}
    schemas/{common.py,nlp.py}
    nlp/{pipeline.py,normalize.py,tokenize.py,statistics.py,special_tokens.py,config.py,version.py}
  resources/
  tests/{unit/,api/}
  fixtures/
```

### .NET additions (later milestones)

```
src/ZabanLab.Application/
  Common/Abstractions/IPersianNlpClient.cs
  Common/Models/Ai/                         # NLP request/response records
  Modules/TextAnalysis/AnalysisRuns/        # commands, queries, handlers, validators
  Modules/TextAnalysis/Texts/               # direct text handlers (M5.3)
src/ZabanLab.Infrastructure/
  Services/PersianNlpClient.cs
  Services/AnalysisRunWorker.cs             # M5.4
  Persistence/Configurations/AnalysisRunConfiguration.cs
  Persistence/Repositories/AnalysisRunRepository.cs
  Persistence/Migrations/<timestamp>_AddAnalysisRuns.cs  # M5.4 only
apps/api/ZabanLab.Api/
  Endpoints/TextAnalysisEndpoints.cs        # M5.3 stateless text routes
  Endpoints/AnalysisRunEndpoints.cs         # M5.4 analysis routes
  Endpoints/HealthEndpoints.cs              # add GET /health/ai (M5.3)
src/ZabanLab.Domain/Modules/TextAnalysis/
  AnalysisRun.cs, AnalysisDocumentResult.cs, AnalysisRunStatus.cs (M5.4)
tests/ZabanLab.UnitTests/
  Application/TextAnalysis..., Infrastructure/PersianNlpClientTests.cs, ...
tests/ZabanLab.IntegrationTests/
  Endpoints/TextAnalysisEndpointTests.cs, Endpoints/AnalysisRunEndpointTests.cs, ...
```

No source files are changed by this design-only task. The only new file is this document.

## Appendix B - Key decisions summary

| Decision | Choice |
|---|---|
| Where NLP runs | Stateless Python FastAPI service, no DB access |
| How published docs reach AI | ASP.NET reads PostgreSQL and sends bounded chunks over authenticated private HTTP |
| Who authorizes | ASP.NET Core only; Python has no user/project model |
| Normalization source of truth | ZabanLab-owned explicit rules with pipeline version; NOT library defaults |
| Tokenizer | Pinned Hazm adapter, evaluated in 5.2; Parsivar evaluation-only |
| Original text | Preserved always; normalized output separate; stored datasets never rewritten |
| Default destructive steps | Off (digit conversion, diacritic removal, Tatweel removal, punctuation removal, stop-word removal, English lowercasing, masking). ZWNJ is always preserved in `standard_v1`. |
| Dataset-version analysis execution | Async durable run in PostgreSQL + in-process .NET worker, no Redis/broker |
| Result storage | Run metadata + summary + per-document summaries; not full normalized text/tokens |
| Reproducibility | Pipeline version + canonical config snapshot/hash + input version/content revision/hashes; old results immutable; new pipeline = new run |
| Deployment | Private `ai-service` Compose container, service Bearer key, no public port, no PostgreSQL credentials |
