# Phase 6.1 - Classification Engine Architecture and Technical Design

Status: design complete, not implemented.
Date: 2026-12-29.
Branch: `feature/phase-5-persian-nlp`.
Base commit: `755a458ec4e968bd25f13f161ea341c947fee559` (Phase 5 committed and pushed).
Related documents: `phase-5-persian-nlp-design.md`, `phase-5.5-evaluation.md`,
`database.md`, `api.md`, `decisions.md`, `security.md`, and
`phase-6-classification-roadmap.md`.

This document is a design only. It does not change any source code, schema, migration,
API contract, dependency or production configuration. It records the repository state at
the base commit, then proposes the Phase 6 Classification Engine architecture.

## 1. Executive summary

ZabanLab today has a stable Phase 5 path: an ASP.NET Core 10 modular monolith with
PostgreSQL, project-level authorization, immutable published dataset versions, a
PostgreSQL-leased background worker, and a stateless Python FastAPI service that does
Persian normalization, tokenization, preprocessing and statistics.

Phase 6 adds supervised text classification. The recommended direction is:

1. Keep `AnalysisRun` and its result schema unchanged. Add a separate classification
   aggregate (`ClassificationRun`) with its own tables and processor. Reuse the proven
   lease-fencing pattern and worker shape, not the `analysis_runs` table.
2. Add project-scoped classification tasks and immutable label-set versions. The first
   release supports single-label multi-class and binary tasks; the schema and contracts
   are prepared for multi-label tasks.
3. Extend the existing `ai_models` placeholder into a real model-version registry. Store
   model binaries behind a dedicated artifact storage abstraction, never in PostgreSQL and
   never in Git. Record artifact checksums and verify them on registration and on load.
4. Execute inference in the Python service through a provider-independent adapter
   registry. ASP.NET Core stays the source of truth for users, authorization, datasets,
   experiments and results. Python stays stateless and never accesses PostgreSQL.
5. Add a separate evaluation capability over persisted predictions and labeled ground
   truth. Evaluation requires explicit test-split labels and guards against using train,
   validation or unlabeled documents.
6. Persist an immutable experiment snapshot for every run so a researcher can reproduce
   the dataset inputs, task and label set, model version, artifact checksums, preprocessing
   and inference configuration, and Python runtime metadata.

The first baseline model in Phase 6.3 should be a CPU-only TF-IDF plus linear classifier
(such as logistic regression or linear SVM). The design does not require a GPU and does not
introduce Redis, Kafka, Celery or any message broker.

## 2. Current-state findings

All findings below come from inspecting the repository at commit `755a458`. Nothing is
assumed from earlier design documents where the code differs.

### 2.1 Solution and layers

- `apps/api/ZabanLab.Api`: ASP.NET Core minimal APIs, OpenAPI, JWT bearer, rate limiting,
  error middleware, correlation ID middleware.
- `src/ZabanLab.Domain`: no dependencies. Modules: Identity, Projects, Datasets,
  TextAnalysis, AiModels, Evaluation, ApiKeys. Entities inherit `Entity` or
  `AuditableEntity`.
- `src/ZabanLab.Application`: CQRS handlers using an in-house `ISender` dispatcher
  (not MediatR), FluentValidation validators, contract records, repository interfaces,
  `IFileStorage` and AI client abstractions.
- `src/ZabanLab.Infrastructure`: EF Core with one `ZabanLabDbContext`
  (`IdentityDbContext`), Npgsql, migrations, repositories, local file storage, typed HTTP
  clients, the analysis worker and processor, options validation.
- `src/ZabanLab.Shared`: shared result and error contracts.
- `services/ai-service`: Python 3.12 FastAPI service managed with `pyproject.toml` and
  `uv.lock`. Production dependencies are only FastAPI, uvicorn, pydantic-settings and
  `hazm==0.12.1`; test dependencies are httpx and pytest.
- Tests: xUnit unit and PostgreSQL integration projects under `tests/`, and pytest tests
  under `services/ai-service/tests/`. The Python evaluation runner and corpus were added in
  Phase 5.5.

### 2.2 Existing domain entities relevant to Phase 6

| Entity | Actual implementation | Reuse for Phase 6 |
|---|---|---|
| `AiModel` (`ai_models`) | `Name`, `Provider`, `Version`, `Description`, `Status` (`Draft`, `Training`, `Active`, `Deprecated`), `IsPublic`. Unique (`Name`, `Version`). Has `Register`, `Activate`, `Deprecate`, `Publish`, `Unpublish`. No repository, handler, endpoint or test uses it. | Extend it into the model-version registry. Do not create a parallel model table. |
| `EvaluationRun` (`evaluation_runs`) | `AiModelId`, optional `ProjectId`, `DatasetName` string, `Status` (`Pending`, `Running`, `Completed`, `Failed`), scalar `Precision`, `Recall`, `F1Score`, timestamps, `FailureReason`. No repository, handler, endpoint or test uses it. No link to `DatasetVersion` or `AnalysisRun`. | Leave it unchanged for compatibility. Do not overload it. Add classification evaluation tables. |
| `TextAnalysisRecord` (`text_analysis_records`) | Legacy synchronous single-label record with `Label`, `Confidence`, optional `AiModelId`, content text, failure reason. Not used by the Phase 5 analysis-run pipeline. | Do not use for Phase 6 results. |
| `AnalysisRun` (`analysis_runs`) | Durable asynchronous run for one Published `DatasetVersion`: project/dataset/version/revision snapshots, `AnalysisType`, canonical `ConfigurationSnapshot` JSONB and SHA-256 `ConfigurationHash`, lifecycle status, counts, Python pipeline/tokenizer metadata, output summary, safe error fields, lease fields (`LockedBy`, `LockedUntilUtc`, `LeaseGeneration`, `AttemptCount`), timestamps. Partial unique active-run index on (`DatasetVersionId`, `AnalysisType`, `ConfigurationHash`). | Preserve unchanged. Reuse its design patterns for classification runs. |
| `AnalysisRunInputDocument` (`analysis_run_inputs`) | Immutable ordered snapshot rows (`AnalysisRunId`, `DatasetDocumentId`, `TextHash`, `DocumentOrder`). Composite key and unique run/document index. | Copy the pattern into classification input snapshots. |
| `AnalysisDocumentResult` (`analysis_document_results`) | One row per run and document with snapshot identity, status (`Completed`, `Failed`), safe error fields, and 23 fixed statistics columns. Unique (`AnalysisRunId`, `DatasetDocumentId`) and (`AnalysisRunId`, `DocumentOrder`). No FK to `dataset_documents`. | Preserve unchanged. Do not add classification columns. Create a separate prediction table. |
| `Dataset`, `DatasetVersion`, `DatasetDocument` | Project-scoped datasets; versions are `Draft`, `Published` or `Discarded`; Published and Discarded are immutable; `ContentRevision` tracks draft content changes; documents store raw text, character count and lower-case SHA-256 `TextHash`, max 100,000 characters, ordered by `CreatedAtUtc` then `Id` in snapshot queries. | Reuse unchanged. Runs and tasks bind to Published versions and document hashes. |
| `ResearchProject`, `ProjectMember`, `ProjectRole` | Owner, Collaborator, Reviewer, Viewer per project; global roles Administrator, Researcher, Reviewer. Project status Draft, Active, ChangesRequested, UnderReview, Approved, Archived, plus soft delete. | Reuse authorization model. Add classification-specific operations. |
| `DatasetAccessRules` | Central table of dataset operations; Phase 5 added `CreateAnalysis` (Admin/Owner/Collaborator) and `ViewAnalysis` (all members). `CanCreateAnalysisInProjectStatus` allows Draft, Active, ChangesRequested and Archived. | Reuse pattern. Add classification rules in the same style, without changing dataset behavior. |

There are no domain events, no value-object base types beyond records used in
Application/contracts, and no separate aggregate-root infrastructure. Domain entities use
private setters, factory methods, `DomainException` and `DomainValidationException`.

### 2.3 Existing application and infrastructure patterns

- Commands and queries are classes plus handlers dispatched by `ISender`; validation uses
  FluentValidation validators invoked before handlers.
- HTTP minimal API groups map one resource route group per endpoint file. Error mapping is
  in `ExceptionHandlingMiddleware`; errors follow the JSON error contract in `api.md`.
- Analysis runs use `AnalysisRunEndpoints`, `CreateAnalysisRun` (resolves dataset and
  authorization, requires Published version, snapshots ordered documents, rejects an active
  duplicate, persists run and input rows in one transaction), `GetAnalysisRun`,
  `ListAnalysisRuns`, `ListAnalysisResults`.
- `AnalysisRunProcessor` claims one run through `IAnalysisRunRepository.TryClaimNextAsync`,
  validates the stored canonical configuration, loads documents in bounded chunks, calls
  `IPersianNlpClient.ProcessAsync` per document outside any database transaction, validates
  Python metadata and statistics (including M2 cross-field checks in
  `AnalysisMetricsValidator`), upserts each result in a short transaction that renews the
  lease, and completes only after re-validating the input snapshot and all result rows.
- `AnalysisRunRepository` implements the PostgreSQL queue: claim uses `FOR UPDATE SKIP
  LOCKED` and PostgreSQL `clock_timestamp()`; every lease-sensitive write locks the run row
  and requires `Status=Processing`, the matching `LockedBy`, an unexpired `LockedUntilUtc`
  and the current `LeaseGeneration`. Stale workers return `null` or `false`.
- `AnalysisRunWorker` is a `BackgroundService` that polls and processes one run per
  iteration. Configuration lives in `AnalysisWorkerOptions` (`Enabled`,
  `PollIntervalMilliseconds`, `LeaseSeconds`, `ChunkSize`, `WorkerId`) with startup
  validation that the lease exceeds the processing timeout plus a safety margin.
- `PersianNlpClient` is a typed `HttpClient` with explicit timeouts, bounded retries for
  transient failures, Bearer service-key auth, correlation ID propagation, strict response
  validation and mapping to `ExternalServiceException`.
- The legacy `IAiServiceClient`/`AiServiceClient` calls `api/v1/analyze`, which does not
  exist in the Python service. It is a Phase 1 placeholder and is not used by `AnalysisRun`.
  Phase 6 must not build on this placeholder.
- Storage: `IFileStorage` / `LocalFileStorage` store dataset assets under a canonical root
  with server-generated keys that match `^assets/[0-9]{4}/[0-9]{2}/[0-9a-f]{32}\.[a-z0-9]{1,10}$`,
  reject path traversal and reparse points, enforce extension allowlist and size limit, and
  compute SHA-256 on save. It is specialized for dataset assets; its key pattern would not
  accept model artifacts.
- Migrations are EF Core code-first migrations with a model snapshot, one new migration per
  logical change. PostgreSQL enum columns are stored as strings. JSON columns use `jsonb`.

### 2.4 Existing Python service

- `create_app(settings)` in `app/main.py` builds FastAPI, configures logging, attaches
  `PersianNlpPipeline`, registers `CorrelationIdMiddleware`, error handlers, health routes
  and the `/api/v1` router.
- `/api/v1` requires a service Bearer key in constant time (`app/core/security.py`),
  configured with `AI_SERVICE_API_KEY` as `SecretStr`; missing key fails closed with 503 in
  relaxed environments and stops startup outside development/test. `AI_` is the environment
  prefix.
- Configuration has explicit limits: `max_text_length` (100,000), `max_batch_items` (100),
  `max_batch_characters` (1,000,000). The two batch limits exist in settings but no batch
  route uses them yet.
- Routes in `app/api/v1/routes/nlp.py` are single-text endpoints: normalize, tokenize,
  statistics, process. Responses are strict Pydantic models with `extra="forbid"`, include
  `serviceVersion`, `pipelineVersion`, `configurationHash`, applied configuration and steps.
- `app/nlp/pipeline.py` is pure Python without HTTP imports. `app/nlp/version.py` holds
  explicit version constants; behavior changes require a new pipeline version.
- `evaluation/` is a standard-library-only runner and versioned JSON corpus separate from
  production modules; generated results go to `evaluation/results/` which is git-ignored.
- No model loading, model registry, artifact handling, pickle/joblib/sklearn/numpy
  dependency or classification route exists yet.

### 2.5 Existing limitations and gaps

1. `AiModel` is metadata only: no family/adapter, task compatibility, input/output schema,
   artifact reference, checksum, configuration schema, license, lifecycle beyond four states,
   or API.
2. `EvaluationRun` cannot represent Phase 6 evaluation: it has no dataset version, label set,
   split, confusion matrix, per-class metrics, averaging modes or output linkage. It is not
   exposed and has no tests. It should not be extended in place.
3. `AnalysisRun` is specialized to text statistics: its `AnalysisType` supports only
   `TextPreprocessing` at runtime, the `ConfigurationSnapshot` schema is fixed to
   normalization options, `AnalysisMetricsValidator` enforces statistics semantics, and
   `AnalysisDocumentResult` has 23 fixed statistics columns. Adding classification
   predictions to this table would create sparse rows and mix two unrelated result contracts.
4. There is no classification task, label taxonomy, annotation, ground-truth or split model.
5. There is no artifact storage abstraction for model binaries. `IFileStorage` is bound to
   the dataset asset key pattern.
6. The Python service has no batch inference contract, no model adapter boundary, no model
   artifact root configuration, no inference concurrency limit and no model runtime metadata
   beyond pipeline/service versions.
7. There is no application-level evaluation engine. The Phase 5.5 runner evaluates the NLP
   pipeline corpus, not classification accuracy.
8. Existing docs describe the system up to Phase 5.5 only.

## 3. Design principles and non-goals

Principles:

- Preserve Phase 1-5 behavior. Existing tables, endpoints, DTOs, error codes, migrations
  and tests for datasets, projects, auth, Persian NLP and analysis runs stay valid.
- ASP.NET Core is the source of truth. Python is a stateless inference service and never
  accesses PostgreSQL.
- Scientific correctness first: immutable inputs, explicit label versions, explicit splits,
  no silent evaluation on unlabeled or training data, deterministic snapshot hashes, and
  artifact checksum verification.
- Extensible model adapters: adding a model family must not change the run workflow or the
  database schema.
- Bounded resources: bounded batches, bounded text sizes, bounded model cache, explicit
  timeouts and leases, and CPU-first execution with a future GPU adapter path.
- No paid external API is assumed. No GPU, Docker, Redis or broker is required.
- Fail closed: a changed input, mismatched artifact, incompatible task, invalid response or
  inconsistent stored result fails the operation with a safe stable error code.

Non-goals for the initial Phase 6 release:

- Model training UI, automated training orchestration and hyperparameter search.
- Deep learning or transformer fine-tuning (supported later by the adapter boundary).
- Multi-label runtime in the first execution release (schema and contracts prepared).
- Human-review UI, explanation generation, active learning, calibration, drift monitoring.
- Frontend implementation, deployment pipeline changes, object storage implementation.
- Changes to the Phase 5 analysis-run API or database tables.

## 4. System architecture

```mermaid
flowchart LR
    subgraph Client[Researcher client]
        APIUser[HTTP client]
    end

    subgraph DotNet[ASP.NET Core API - source of truth]
        Auth[JWT auth and project authorization]
        Tasks[Classification tasks and label sets]
        Registry[Model registry and artifact metadata]
        Runs[Classification run endpoints]
        Evals[Evaluation endpoints]
        Storage[Model artifact storage]
        Worker[ClassificationRunWorker with leases]
        Processor[ClassificationRunProcessor]
        DB[(PostgreSQL)]
        ClientHttp[Classification HTTP client]
        AssetStore[Dataset content and IFileStorage]
    end

    subgraph Python[Python FastAPI AI service - stateless]
        Api[Internal authenticated API]
        Adapters[Adapter registry]
        Baseline[CPU baseline adapter]
        Future[Future adapters]
        ArtifactReader[Read-only model artifact root]
        Nlp[Phase 5 NLP pipeline for preprocessing]
    end

    APIUser --> Auth
    Auth --> Tasks
    Auth --> Runs
    Auth --> Evals
    Auth --> Registry
    Tasks --> DB
    Registry --> DB
    Registry --> Storage
    Runs --> DB
    Evals --> DB
    Worker --> Processor
    Processor --> DB
    Processor --> AssetStore
    Processor --> ClientHttp
    ClientHttp -->|Bearer service key| Api
    Api --> Adapters
    Adapters --> Baseline
    Adapters --> Future
    Baseline --> ArtifactReader
    Storage -.->|shared read-only volume or future download| ArtifactReader
    Adapters --> Nlp
```

Component responsibilities:

| Component | Responsibility |
|---|---|
| Classification task module | Project-scoped tasks, immutable label-set versions, label validation, task status. |
| Model registry module | Model version metadata, task compatibility, output schema, artifact records, lifecycle and visibility. |
| Artifact storage | Write, read, hash and delete model artifacts behind an abstraction. Local root first; object storage later. |
| Classification run module | Experiment creation, snapshot, authorization, duplicate-active protection, query endpoints. |
| Classification worker/processor | Lease claim, bounded batch orchestration, HTTP inference call, contract validation, result persistence, completion, recovery. |
| Classification HTTP client | Typed client to Python with timeout, retry, service auth, correlation ID and strict response parsing. |
| Annotation module (6.5) | Label assignment per document/task/label-set/split with provenance and validation. |
| Evaluation module (6.6) | Deterministic metrics from predictions vs labeled test ground truth, with leakage guards. |
| Python classification module | Request validation, adapter resolution, lazy artifact loading and checksum verification, batched inference, response construction, runtime metadata. |
| Python adapter implementations | Model-family-specific loading and prediction, isolated from HTTP and preprocessing. |

## 5. Classification domain model

### 5.1 Task, label set and annotation

A classification task is a project-scoped definition of what is being classified and how
labels are structured. It is not a model and not a dataset. Tasks are owned by a project so
authorization reuses project membership and roles.

- **ClassificationTask**: identity, `ProjectId`, name, optional description, `TaskKind`
  (`SingleLabel` or `MultiLabel`), `Status` (`Draft`, `Active`, `Deprecated`), current
  `LabelSetVersionId`, creator and timestamps. Unique active name per project (case
  insensitive or normalized) to avoid duplicate experiments.
- **LabelSetVersion**: an immutable versioned taxonomy of a task. Fields: id, `TaskId`,
  sequential `Version` starting at 1, `IsMultiLabel` flag (must match task kind),
  canonical hash of the ordered label codes and names, optional notes, created metadata.
  Editing labels or task kind creates a new version; an existing version is never mutated.
  Annotations, models and runs reference a label-set version id, never "the latest labels".
- **ClassificationLabel**: one label inside a label-set version. Fields: id, label-set
  version id, `Code` (stable machine key, lower-case ASCII, e.g. `positive`), `DisplayName`
  (Persian or English text), optional description, `SortOrder`. Unique (`LabelSetVersionId`,
  `Code`) and (`LabelSetVersionId`, `SortOrder`). At least two labels are required to
  activate a label set. `Code` is the value returned by models and stored in predictions;
  display names may change only through a new version.
- **ClassificationAnnotation** (ground truth): assignment of one or more labels to one
  document of a specific dataset version for a specific task and label-set version.
  Fields: task id, label-set version id, dataset version id, document id, document text
  hash, `Split` (`Unassigned`, `Train`, `Validation`, `Test`), source/provenance
  (`Human`, `Imported`, `ModelAssisted`), annotator user id when human, status
  (`Draft`, `Submitted`, `Adjudicated`, `Rejected`), timestamps. A separate
  `ClassificationAnnotationLabel` table holds the selected label codes so multi-label
  annotations need no schema change. An annotation must match the document family:
  the referenced dataset version is a Published version, the document belongs to that
  version, and the stored `TextHash` equals the document hash at write time. If the text
  hash differs, the annotation is stale and must be re-confirmed.
- **Dataset-to-label mapping**: annotations are attached to a dataset version via the
  annotation rows, not by mutating `DatasetDocument` or `DatasetVersion`. A dataset can be
  used by several tasks and label sets independently. The mapping is therefore explicit,
  versioned and reproducible, and Phase 4 dataset tables stay unchanged.
- **Splits**: split assignment is part of the annotation or a task-specific split record.
  The first implementation should allow an explicit `Split` per annotation. Moving a
  document between splits is a controlled action that records who changed it and when;
  evaluation snapshots keep the split state used at evaluation time.

### 5.2 First implementation versus future extensions

| Capability | First execution release (6.2-6.4) | Future extension |
|---|---|---|
| Binary classification | Yes: two labels, single-label kind. | Not separate from multi-class. |
| Single-label multi-class | Yes: one predicted label per document, full score map. | - |
| Multi-label classification | Schema, contracts and adapter metadata prepared; API validation rejects with a clear message until a later milestone. | Multi-label scores, thresholds, per-label metrics. |
| Label hierarchy / parent labels | No. Labels are flat and ordered per version. | Hierarchical label sets via a new label-set schema version. |
| Free-text or span labels | No. | Sequence labelling is a separate task family, not text classification. |
| Label renaming in place | No. New label-set version only. | - |
| Dataset label column import | No, except explicit later import tool. | CSV/JSONL import into annotations. |
| Annotations | Minimal create/read/update for a single user; split field available. | Multi-annotator workflow and agreement in 6.5. |
| Model families | TF-IDF + linear classifier baseline. | Naive Bayes, SVM, pipelines, transformers, custom adapters. |
| Top-K output | Full label score map stored; top-K can be derived by clients. | Explicit top-K and threshold configuration. |
| Explanations / human review | No. | Future optional fields/endpoints, not stored now. |

### 5.3 Validation rules (domain and application)

- Label codes: non-empty, max 64 chars, lower-case `[a-z0-9][a-z0-9_-]*`, unique per label
  set version. Display names: non-empty, max 200 chars, unique per label set version
  (case-insensitive after trim) to avoid ambiguous labels.
- A label set version is immutable once created. Any task or run that references it pins
  the version id.
- A task can change kind or labels only by creating a new label-set version. A model's
  output label schema must match the referenced label-set version exactly (same ordered
  codes) for a run to be allowed; label remapping is out of scope for the first release.
- Single-label annotation: exactly one label from the referenced label-set version.
  Multi-label annotation: one or more distinct labels from that version (enforced when
  multi-label runtime is enabled).
- An annotation cannot reference a document whose current `TextHash` differs from the
  annotation's `TextHash`.
- Task, model and run operations respect project status: creating or changing tasks,
  annotations and model bindings is blocked for UnderReview, Approved and Archived
  projects; read-only queries stay allowed. Running inference on a Published version
  follows the analysis rule (Archived allowed, UnderReview/Approved blocked) because it
  does not change dataset content. This rule should be expressed in one domain policy type
  so tests can cover the full matrix.

### 5.4 Domain model diagram

```mermaid
classDiagram
    class ResearchProject
    class DatasetVersion
    class DatasetDocument
    class ClassificationTask {
      Guid Id
      Guid ProjectId
      string Name
      TaskKind Kind
      TaskStatus Status
      Guid CurrentLabelSetVersionId
    }
    class LabelSetVersion {
      Guid Id
      Guid TaskId
      int Version
      bool IsMultiLabel
      string LabelSetHash
    }
    class ClassificationLabel {
      Guid Id
      Guid LabelSetVersionId
      string Code
      string DisplayName
      int SortOrder
    }
    class ClassificationAnnotation {
      Guid Id
      Guid TaskId
      Guid LabelSetVersionId
      Guid DatasetVersionId
      Guid DatasetDocumentId
      string TextHash
      Split Split
      AnnotationStatus Status
    }
    class ClassificationAnnotationLabel {
      Guid AnnotationId
      string LabelCode
    }
    class AiModel {
      Guid Id
      string Name
      string Version
      string ModelFamily
      string AdapterKey
    }
    class ModelArtifact {
      Guid Id
      Guid ModelId
      string Role
      string StorageKey
      string Sha256
      long SizeBytes
    }
    ResearchProject "1" --> "*" ClassificationTask
    ClassificationTask "1" --> "*" LabelSetVersion
    LabelSetVersion "1" --> "*" ClassificationLabel
    ClassificationTask "1" --> "*" ClassificationAnnotation
    LabelSetVersion "1" --> "*" ClassificationAnnotation
    DatasetVersion "1" --> "*" ClassificationAnnotation
    DatasetDocument "1" --> "*" ClassificationAnnotation
    ClassificationAnnotation "1" --> "*" ClassificationAnnotationLabel
    AiModel "1" --> "*" ModelArtifact
```

## 6. Model registry and artifact storage

### 6.1 Separate concepts

Phase 6 must keep these concepts separate in code and schema:

| Concept | Meaning | Where it lives |
|---|---|---|
| Model metadata | Human identity, family, task compatibility, schemas, license, provenance. | `ai_models` and new registry columns. |
| Model version | An immutable row in `ai_models` with a unique (`Name`, `Version`) and immutable artifact checksums once activated. | `ai_models` rows. Version identity is the row id. |
| Model artifact | One or more binary files required to run a model (for example vocabulary/vectorizer plus classifier weights). | Files outside PostgreSQL, described by `model_artifacts`. |
| Model adapter | The code contract that loads a model family and returns predictions. | Python adapter classes keyed by `AdapterKey` and version. |
| Deployment / runtime instance | A live process or external inference endpoint hosting a model. | Not implemented in Phase 6. A future table/abstraction can map adapters to endpoints; no table is created now. |

The existing `AiModel` is already version-shaped because of unique (`Name`, `Version`).
Keeping one row per model version avoids a breaking split of the existing table.

### 6.2 Extending `AiModel`

Add these fields to `ai_models` (all nullable or defaulted for existing rows, so the
migration is additive and safe):

- `ModelKey` (stable machine key, unique with `Version`; `Name` remains display text) - or
  keep (`Name`, `Version`) unique and add `Family` + `AdapterKey`. Recommendation: keep the
  existing unique (`Name`, `Version`) and add `ModelFamily` (for example
  `tfidf_logistic_regression`), `TaskType` (`TextClassification`), `AdapterKey`
  (`sklearn-linear-v1`), `AdapterVersion` (`1`), `InputSchemaVersion`, `OutputSchemaVersion`.
- `Status`: extend `ModelStatus` with `Validated` and `Revoked` while keeping stored
  strings compatible (`Draft`, `Training`, `Active`, `Deprecated` already exist). Only
  `Active` models can be selected for a new run; `Deprecated` and `Revoked` remain
  resolvable for auditing existing runs but block new runs. `Revoked` also blocks retries
  of existing runs when artifact integrity fails; the run fails closed.
- `LabelSetPolicy`: how the model's output labels relate to a task label set. First release:
  `ExactCodeSet` - the model's `OutputLabelCodes` JSON array must equal the ordered codes of
  the pinned label-set version. Future policies: mapping table.
- `OutputLabelCodes` (`jsonb` ordered array of strings), `InputRequirements` (`jsonb`, e.g.
  encoding, max length, minimum text length, normalized or raw input), `ModelConfiguration`
  (`jsonb` canonical defaults), `ModelConfigurationSchemaVersion`, `TrainingSnapshot`
  (`jsonb` optional metadata recorded at training time: dataset version id, label-set
  version id, document hashes hash, split counts, seed, library versions).
- `License`, `Source`, `Citation`, `Notes` (short text), `IsPublic` (already exists),
  `ReleaseNotes`.
- Artifact summary fields are derived from `model_artifacts`; do not duplicate binary data.

`model_artifacts` table: `Id`, `ModelId` FK (`Restrict`), `Role` (`Primary`, `Tokenizer`,
`Vectorizer`, `Config`, `Auxiliary`), `StorageKey`, `ContentType`, `Format` (for example
`skops`, `onnx`, `json`), `Sha256`, `SizeBytes`, `CreatedAtUtc`. Unique (`ModelId`,
`Role`, `StorageKey`). Every artifact row is immutable. Changing an artifact requires a new
model version. This supports multi-file pipelines without schema changes.

### 6.3 Artifact storage abstraction

Add `IModelArtifactStorage` in Application, implemented by `LocalModelArtifactStorage` in
Infrastructure:

- Methods: save stream with max bytes and allowed formats, open read, get info, delete
  (lifecycle/admin only), compute/verify SHA-256, resolve a safe local path only inside the
  configured artifact root.
- Storage keys are server-generated: `models/{modelId}/{sha256}.{ext}`. The service rejects
  `..`, rooted paths, backslashes, symlinks/reparse points and unknown extensions, following
  the same defensive pattern as `LocalFileStorage`.
- Configuration is a new `ModelStorage` section (`RootPath`, `MaxArtifactBytes`, allowed
  formats, read-only root exposed to Python). `StorageOptions` and `IFileStorage` for
  dataset assets are not changed.
- The database stores only metadata, storage key and checksum. Model binaries are never in
  PostgreSQL and never in Git. `.gitignore` should exclude any local artifact root used in
  development, and deployment docs must state the backup requirement.
- Future object storage (S3-compatible or similar) implements the same interface. Python
  access then changes from a read-only shared volume to a controlled download or presigned
  URL handled by the adapter loader. The run snapshot and artifact metadata do not change.

### 6.4 Lifecycle and compatibility

1. `Draft`: metadata created; artifacts may be uploaded and checked.
2. `Validated`: artifacts exist, checksums verified, adapter resolves and reports compatible
   schema (optional dry-run). No new project runs yet unless an admin activates it.
3. `Active`: selectable for new classification runs. Activation requires complete metadata,
   at least one primary artifact, matching adapter key, declared label codes and a
   successful adapter compatibility check.
4. `Deprecated`: hidden from default model selection, still shown for existing runs.
   Existing runs may retry only if their snapshot references it and it is not revoked;
   new runs blocked.
5. `Revoked`: integrity or safety problem. New runs blocked; retries fail closed with
   `classification.model_integrity_failed`. The model row and artifacts stay for audit.

A Python-side compatibility check should confirm that the model's artifact format is
supported and that its embedded label codes equal `OutputLabelCodes`; a mismatch rejects
activation. Model selection at run creation also checks task compatibility, label-set
compatibility, publication visibility and project access.

## 7. Model adapter architecture

Inference runs in Python, so the primary adapter boundary is in Python. On the .NET side we
do not implement model-specific interfaces such as `IClassificationModel` that execute
locally. Instead .NET owns a stable service contract and validates every response. This
avoids duplicating model logic in two languages and keeps Python as the only place that
loads model binaries.

Responsibilities on the .NET side:

- `IClassificationModelClient` (typed HTTP client): sends one bounded batch request with
  snapshot identity, task/label metadata, model adapter key and version, artifact
  references with checksums, preprocessing and inference configuration, and returns the
  typed response. It handles auth, correlation ID, timeouts, bounded retries for transient
  transport failures and error mapping. It contains no model-family logic.
- `IClassificationResponseValidator`: validates response contract version, echoed run and
  snapshot/config hashes, model identity, artifact checksum echo, item count and order,
  item IDs/hashes, label codes, score ranges/finiteness and single-label normalization. A
  failure is a contract mismatch and fails the run; no partial write occurs.
- `IAiServiceInfoProvider` (existing health/info pattern) for version readiness checks.

Responsibilities on the Python side (provider-independent execution interface):

- `ClassificationModelAdapter` protocol: `adapter_key`, `adapter_version`,
  `supported_formats`, `validate_metadata(model_metadata)`, `load(artifact_paths,
  expected_checksums)`, `predict(items, config) -> per-item scores`, `describe_runtime()`.
- `ClassificationAdapterRegistry`: maps `(adapter_key, adapter_version)` to an adapter
  class. Unknown or unsupported adapter versions return a stable
  `classification.adapter_unavailable` error.
- `ModelArtifactResolver`: maps artifact references from the request to verified local
  paths under the configured read-only artifact root, verifies each SHA-256 and refuses
  path escapes. It never accepts arbitrary client paths; only the configured root plus
  relative storage keys that match the generated key pattern.
- `ModelLoader` / cache: lazy loading per `(artifactId, sha256, adapterKey,
  adapterVersion)`, a lock against duplicate loads, a bounded LRU cache and explicit
  eviction. Loading happens outside request validation; a failed load returns
  `classification.model_integrity_failed` or `classification.model_unavailable` and never
  crashes the process.

Separation of concerns: discovery is the registry; loading and checksum verification is the
loader/resolver; inference is the adapter; output validation is Pydantic plus a contract
validator at both ends. Adding a new model family means adding an adapter module and
registering it; neither `ClassificationRunProcessor`, endpoints, nor database tables change.
Adapters receive already-prepared text and a preprocessing configuration; if a model
requires its own internal preprocessing, it must declare it in model metadata and snapshot
it. The Phase 5 NLP pipeline stays available as an optional, explicit preprocessing step,
not a hidden dependency of every adapter.

## 8. Classification execution lifecycle

### 8.1 Lifecycle steps

1. Researcher creates a classification experiment by POSTing a run request with dataset
   version route parameters, `taskId`, optional `labelSetVersionId` (defaults to task's
   current version), `modelId` and optional `options` (preprocessing and inference
   overrides inside allowed bounds).
2. Authorization is validated: authenticated user, Admin/Owner/Collaborator on the project
   for create, project status policy, Published version, non-empty documents, model
   visibility/status, task belongs to project and is Active.
3. Published `DatasetVersion` is validated and its ordered documents are snapshotted
   (document ids, external ids, text hashes) into `classification_run_inputs`.
4. Task and label-set version are resolved and validated: task kind supported by runtime,
   label set active and compatible with the model's `OutputLabelCodes`, preprocessing
   configuration valid.
5. Model and version are resolved: row exists, status Active (or allowed for reprocessing
   of the same snapshot), adapter key supported, artifacts and checksums present.
6. The experiment configuration is snapshotted into canonical JSON with SHA-256. A second
   active run for the same dataset version, task, label set, model and snapshot hash
   returns 409.
7. A `ClassificationRun` in Pending and its input snapshot rows are persisted atomically.
   The endpoint returns 202 with a `Location` header.
8. A worker claims the run with PostgreSQL `FOR UPDATE SKIP LOCKED` and an expiring lease,
   incrementing `LeaseGeneration` and `AttemptCount`. Worker restarts or crashes are
   recovered by lease expiry; stale workers are fenced out by lease generation.
9. Documents are loaded in bounded chunks. Each chunk is converted to a bounded inference
   batch. No database transaction is held during HTTP calls.
10. The Python classification endpoint executes inference for the batch using the exact
    snapshot model, artifacts, label set and configuration. It returns predictions and
    runtime metadata.
11. Predictions and scores are validated by .NET (schema, labels, ranges, finiteness,
    identity echoes, metadata consistency across retries) and cross-checked against the
    stored snapshot before persistence.
12. Predictions are persisted per document in short transactions that renew the lease and
    recompute counters from authoritative result rows. Persistence is idempotent per
    (run, document) and (run, document order).
13. The run is completed only after all input documents have valid predictions and the
    input snapshot hash still matches the current Published version. Run status and
    summary metadata are updated in the same final transaction.
14. The researcher retrieves run status, summary, predictions, and later evaluations
    through project-member read endpoints.

### 8.2 ClassificationRun versus extending AnalysisRun

| Aspect | Extend `AnalysisRun` with classification fields/modes | Separate `ClassificationRun` tables |
|---|---|---|
| Phase 5 impact | Risky. Processor, configuration parser, metrics validator, DTOs, unique indexes and tests are statistics-specific. | None. `analysis_runs` and `analysis_document_results` stay untouched. |
| Result schema | Sparse statistics columns or a generic JSON blob that hides schema. Predictions and probabilities need their own constraints. | Dedicated `classification_predictions` with label codes, scores JSONB, status and error fields. |
| Configuration snapshot | Existing canonical schema is fixed to normalization options. Needs branching and version bump. | Own canonical snapshot schema, hash and validator. |
| Authorization and routes | Analysis routes are dataset-version scoped and statistics-labeled. | Classification routes are dataset-version scoped with task/model validation. |
| Worker | One run loop mixing unrelated failure, batching and metadata rules. Higher regression risk. | Own processor and worker using the same proven lease pattern. Some queue SQL is similar. |
| Reuse | Reuses repository and worker code. | Reuses patterns, lease semantics, HTTP client conventions and tests approach. |

Recommendation: introduce a separate `ClassificationRun` aggregate and tables with its own
processor and `ClassificationRunWorker`, sharing configuration and infrastructure
conventions but not tables. Duplicating a small amount of lease SQL is preferable to
coupling two scientific result contracts. If the shared lease code grows, extract a small
internal helper later without changing either schema.

### 8.3 Execution sequence

```mermaid
sequenceDiagram
    autonumber
    participant R as Researcher
    participant API as ASP.NET Core API
    participant DB as PostgreSQL
    participant W as ClassificationRunWorker
    participant P as ClassificationRunProcessor
    participant PY as Python FastAPI service

    R->>API: POST classification-runs
    API->>API: JWT, project role, Published version, task, model checks
    API->>DB: snapshot documents, validate active duplicate
    API->>DB: insert ClassificationRun Pending, input rows, snapshot
    API-->>R: 202 Accepted with run id and Location

    W->>P: ProcessNextAsync
    P->>DB: claim run FOR UPDATE SKIP LOCKED, increment LeaseGeneration
    loop bounded chunks
        P->>DB: read document chunk and verify hashes
        P->>PY: POST /api/v1/classification/predict with snapshot and batch
        PY->>PY: validate request, verify artifacts, load adapter
        PY->>PY: run inference, validate labels and scores
        PY-->>P: predictions and runtime metadata
        P->>P: validate response, labels, scores, metadata echo
        P->>DB: upsert batch results under active lease generation
    end
    P->>DB: verify all results and input snapshot, complete run
    R->>API: GET run, predictions, evaluation
    API->>DB: read run, predictions, metrics
    API-->>R: status and results
```

### 8.4 Batching, retry and failure semantics

- Batch size is bounded by the processor `ChunkSize`, the Python `max_batch_items` and
  `max_batch_characters`. A document that alone exceeds the configured character limit is
  rejected at run creation or marked as a failed input deterministically; the Phase 4
  document limit is 100,000 characters per document.
- The processor sends one HTTP batch per chunk. Batches are idempotent because inference is
  stateless and the snapshot is fixed. On a transient transport failure the client may
  retry the same batch with the same snapshot; on persistent failure the run fails with
  `classification.external_service_failed`.
- If a document already has a valid Completed prediction from a previous attempt, the
  processor skips it without calling Python, matching Phase 5 recovery behavior.
- Failure classes:
  - external service unavailable or HTTP 5xx after retries -> fail run
    `classification.external_service_failed`;
  - response schema, identity, label set, score range or metadata mismatch -> fail run
    `classification.contract_mismatch`;
  - stored snapshot/configuration invalid -> fail run `classification.invalid_configuration`
    or `classification.invalid_metadata`;
  - published dataset content changed since snapshot -> fail run
    `classification.input_changed`;
  - stored predictions inconsistent with snapshot -> fail run
    `classification.result_integrity_failed`;
  - Python reports artifact checksum mismatch or unsupported adapter -> fail run
    `classification.model_integrity_failed` or `classification.contract_mismatch`;
  - unexpected processor error -> fail run `classification.processing_failed`.
- A run terminal Completed requires every input document to have one valid Completed
  prediction. Failed document predictions are stored only for diagnostics and make the run
  Failed; the run never reports Completed with hidden missing predictions.
- A stale worker that loses its lease cannot write predictions, metadata, completion or
  failure. It exits quietly; the new lease owner resumes from persisted state.

## 9. Reproducibility strategy

Every classification run stores an immutable experiment snapshot. The snapshot is canonical
JSON (`AnalysisJson` style, deterministic property order, UTF-8) and its SHA-256 is stored
alongside. The snapshot is written once at creation and is never recomputed from mutable
rows. The worker strictly parses it and fails closed when it is invalid or its hash differs.

Required snapshot content:

| Field group | Stored values | Why |
|---|---|---|
| Dataset inputs | ProjectId, DatasetId, DatasetVersionId, VersionNumber, ContentRevision, InputCount; `classification_run_inputs` with ordered DocumentId, ExternalId, TextHash. | Binds the run to exact documents and order; detects changed content. |
| Task | TaskId, TaskName snapshot, TaskKind, LabelSetVersionId, LabelSetVersion number, LabelSetHash, ordered label codes and display names, LabelSchemaVersion. | The task taxonomy can evolve; the run must state the exact labels it used. |
| Model | ModelId, Name, Version, ModelFamily, AdapterKey, AdapterVersion, ModelConfiguration (canonical), OutputLabelCodes, artifact list with artifact id, role, format, storage key reference, Sha256, SizeBytes. | Identifies the exact model version and binaries. |
| Preprocessing | Normalization options if Phase 5 preprocessing is enabled, preprocessing policy id and version, tokenizer implementation/version if used, or explicit `none`. | Classification scores depend on text preparation. |
| Inference | Batch configuration, optional threshold/top-K settings, seed if the adapter is stochastic, adapter configuration. | Reproduces decisions and stochastic behavior. |
| Contract versions | Classification contract version, snapshot schema version, label schema version, output schema version. | Allows forward-compatible reader logic. |
| Runtime metadata (persisted on first response) | ServiceVersion, classification pipeline version, adapter version, Python version, relevant library versions (for example hazm, scikit-learn, numpy), artifact checksum echo. | Records the environment that produced scores. |

Determinism rules:

- Identical artifact checksum, identical preprocessing and inference config, identical
  snapshot and runtime versions should reproduce the same predicted labels. Floating-point
  scores may differ in low-order digits across BLAS/hardware versions; the system records
  the runtime versions and stores the actual returned scores rather than promising
  bit-identical floats across machines.
- Python metadata from the first successful batch is persisted on the run and validated on
  every later response and retry; a changed service or adapter version fails the run with
  `classification.contract_mismatch`.
- Runtime metadata is not known at run creation; it is filled under the active lease and
  the run is not Completed until it is complete. A completed run can then be reproduced with
  the recorded environment or intentionally re-run as a new experiment.
- Artifacts are retained while any run references them. Deletion must be blocked when
  referenced by a run or evaluation (FK `Restrict`/application guard), or explicitly marked
  revoked.

## 10. Database design

All new tables follow existing conventions: snake_case table names, UUID primary keys,
enums stored as strings, `jsonb` for structured metadata, `timestamptz` for UTC times, and
explicit indexes for the worker queue and access paths. Enums use new `Classification`
module namespaces. Existing tables are not renamed.

```mermaid
erDiagram
    research_projects ||--o{ classification_tasks : owns
    classification_tasks ||--o{ classification_label_set_versions : versions
    classification_label_set_versions ||--o{ classification_labels : contains
    classification_tasks ||--o{ classification_annotations : labels
    classification_label_set_versions ||--o{ classification_annotations : uses
    dataset_versions ||--o{ classification_annotations : provides
    dataset_documents ||--o{ classification_annotations : labeled
    classification_annotations ||--o{ classification_annotation_labels : has
    ai_models ||--o{ model_artifacts : stores
    research_projects ||--o{ classification_runs : owns
    dataset_versions ||--o{ classification_runs : analyzed
    classification_tasks ||--o{ classification_runs : evaluated_with
    classification_label_set_versions ||--o{ classification_runs : pins
    ai_models ||--o{ classification_runs : runs_with
    classification_runs ||--o{ classification_run_inputs : snapshots
    classification_runs ||--o{ classification_predictions : produces
    classification_runs ||--o{ classification_evaluations : evaluated_by
    classification_evaluations ||--o{ classification_evaluation_class_metrics : reports
```

Proposed tables (created in Phase 6.2-6.6, not now):

1. `classification_tasks`: `Id`, `ProjectId` FK `Restrict`, `Name` varchar(200),
   `Description` varchar(2000) null, `Kind` string enum, `Status` string enum,
   `CurrentLabelSetVersionId` nullable FK, `CreatedByUserId` nullable FK `SetNull`,
   timestamps. Unique active name per project (application rule plus normalized column or
   case-insensitive index). Index (`ProjectId`, `CreatedAtUtc`).
2. `classification_label_set_versions`: `Id`, `TaskId` FK `Restrict`, `Version` int,
   `IsMultiLabel` bool, `LabelSetHash` varchar(64), `Notes` varchar(1000) null, creator and
   timestamps. Unique (`TaskId`, `Version`). Immutable after insert.
3. `classification_labels`: `Id`, `LabelSetVersionId` FK `Restrict`, `Code` varchar(64),
   `DisplayName` varchar(200), `Description` varchar(1000) null, `SortOrder` int. Unique
   (`LabelSetVersionId`, `Code`) and (`LabelSetVersionId`, `SortOrder`).
4. `classification_annotations`: `Id`, `TaskId` FK `Restrict`, `LabelSetVersionId` FK
   `Restrict`, `DatasetVersionId` FK `Restrict`, `DatasetDocumentId` uuid (no FK, snapshot
   pattern like analysis results), `ExternalId` varchar(100) null, `TextHash` varchar(64),
   `Split` string enum, `Source` string enum, `Status` string enum, `AnnotatorUserId`
   nullable FK `SetNull`, `AdjudicatedByUserId` nullable, timestamps. Indexes on
   (`TaskId`, `LabelSetVersionId`, `DatasetVersionId`, `Split`) and (`DatasetDocumentId`).
   Uniqueness policy for multiple annotators is finalized in 6.5; a partial unique index for
   the resolved annotation can be added then.
5. `classification_annotation_labels`: composite key (`AnnotationId`, `LabelCode`), FK
   cascade to annotations, cascade restrict-like checks in application. Label code is
   validated against the annotation's label-set version by the domain/application.
6. `ai_models` (extended): additive nullable columns listed in Section 6.2 plus indexes on
   (`Status`, `TaskType`), (`IsPublic`, `Status`). Keep unique (`Name`, `Version`).
7. `model_artifacts`: `Id`, `ModelId` FK `Restrict`, `Role` string enum, `StorageKey`
   varchar(300), `ContentType` varchar(100), `Format` varchar(30), `Sha256` varchar(64),
   `SizeBytes` bigint, `CreatedAtUtc`. Unique (`ModelId`, `Role`, `StorageKey`). No binary
   column.
8. `classification_runs`: `Id`, `ProjectId` FK `Restrict`, `DatasetId` FK `Restrict`,
   `DatasetVersionId` FK `Restrict`, `DatasetVersionNumber` int, `ContentRevision` int,
   `TaskId` FK `Restrict`, `LabelSetVersionId` FK `Restrict`, `ModelId` FK `Restrict`,
   `AdapterKey` varchar(100), `AdapterVersion` varchar(50), `ModelFamily` varchar(100),
   `ConfigurationSnapshot` jsonb, `ConfigurationHash` varchar(64), `SnapshotSchemaVersion`
   varchar(20), `Status` string enum (`Pending`, `Processing`, `Completed`, `Failed`),
   `InputCount`, `CompletedCount`, `FailedCount`, `AttemptCount`, `PipelineVersion`,
   `ServiceVersion`, runtime metadata fields (Python version, library versions JSONB,
   adapter version, pipeline version), `OutputSummary` jsonb, `SummarySchemaVersion`,
   `ErrorCode` varchar(64), `ErrorMessage` varchar(500), lease fields (`LockedBy`,
   `LockedUntilUtc`, `LeaseGeneration` bigint), `RequestedByUserId` nullable FK `SetNull`,
   timestamps. Indexes:
   - unique partial `IX_classification_runs_ActiveSnapshot` on (`DatasetVersionId`,
     `TaskId`, `LabelSetVersionId`, `ModelId`, `ConfigurationHash`) where status is
     `Pending`/`Processing`;
   - (`DatasetVersionId`, `CreatedAtUtc`) for listing;
   - (`Status`, `LockedUntilUtc`, `CreatedAtUtc`) for worker claim;
   - indexes on `ProjectId`, `TaskId`, `ModelId`, `RequestedByUserId`.
9. `classification_run_inputs`: composite key (`ClassificationRunId`, `DocumentOrder`), FK
   cascade to runs, `DatasetDocumentId` uuid, `ExternalId` varchar(100) null, `TextHash`
   varchar(64). Unique (`ClassificationRunId`, `DatasetDocumentId`).
10. `classification_predictions`: `Id` UUID, `ClassificationRunId` FK cascade,
    `DatasetDocumentId` uuid, `ExternalId` null, `TextHash` varchar(64), `DocumentOrder`
    int, `Status` string enum (`Completed`, `Failed`), `PredictedLabelCode` varchar(64)
    null, `Scores` jsonb null (object `{labelCode: score}`), `ScoreSchemaVersion`
    varchar(20), `ErrorCode` varchar(64) null, `ErrorMessage` varchar(500) null,
    `ModelIdentity` jsonb null or separate echoed checksum column, `CreatedAtUtc`,
    `UpdatedAtUtc`. Unique (`ClassificationRunId`, `DatasetDocumentId`) and
    (`ClassificationRunId`, `DocumentOrder`). No FK to `dataset_documents`.
11. `classification_evaluations`: `Id`, `ProjectId` FK `Restrict`,
    `ClassificationRunId` FK `Restrict`, `TaskId`, `LabelSetVersionId`,
    `DatasetVersionId`, `ModelId`, `SplitFilter` (must be `Test` for standard evaluation),
    `AnnotationSnapshotHash` varchar(64), `PredictionsSnapshotHash` varchar(64),
    `Status` string enum, `Accuracy` numeric(9,6) null, `MacroPrecision`, `MacroRecall`,
    `MacroF1`, `MicroPrecision`, `MicroRecall`, `MicroF1`, `WeightedPrecision`,
    `WeightedRecall`, `WeightedF1`, `LabeledCount`, `EvaluatedCount`, `SkippedCount`,
    `FailureReason` varchar(1000), creator/timestamps. Indexes on (`ProjectId`,
    `CreatedAtUtc`), (`ClassificationRunId`), (`TaskId`, `ModelId`).
12. `classification_evaluation_class_metrics`: `Id`, `EvaluationId` FK cascade,
    `LabelCode` varchar(64), `Support` int, `TruePositives`, `FalsePositives`,
    `FalseNegatives`, `Precision`, `Recall`, `F1Score`, `ConfusionMatrix` jsonb (or a
    separate confusion cell table; JSONB is acceptable because matrix size equals label
    count squared and is only read as a whole). Unique (`EvaluationId`, `LabelCode`).

Migration strategy: one additive migration per milestone; no destructive changes to
existing tables; `ai_models` columns nullable/defaulted; no existing row rewritten except
safe defaults. EF Core configurations follow existing `IEntityTypeConfiguration` files,
stored enum conversions and explicit index names. Duplicate-safety checks in data
migrations follow the Phase 5 pattern if a unique index could conflict. Tests use a
dedicated test database only.

Sensitive data: raw document text and label names of possibly sensitive documents are not
stored in predictions or evaluation tables. Persist document ids, hashes, label codes and
numeric scores only. `ErrorMessage` contains safe messages, never text, stack traces, URLs
or secrets.

## 11. API contracts

All routes are under the existing `/api/v1` versioned group, use JWT bearer auth, the
existing pagination conventions (`page` defaults to 1, `pageSize` defaults to 20, max 100)
and the existing error contract:

```json
{
  "error": {
    "code": "validation.failed",
    "message": "The request is invalid.",
    "details": { "taskId": ["..."] },
    "correlationId": "..."
  }
}
```

### 11.1 Proposed endpoints by milestone

| Milestone | Method and path | Auth / rule | Response |
|---|---|---|---|
| 6.2 | `POST /api/v1/projects/{projectId}/classification-tasks` | Admin/Owner/Collaborator; project editable status | 201 task DTO |
| 6.2 | `GET /api/v1/projects/{projectId}/classification-tasks` | Admin or project member; paginated | paged task summaries |
| 6.2 | `GET /api/v1/projects/{projectId}/classification-tasks/{taskId}` | Admin or project member | task DTO with current label set |
| 6.2 | `PATCH /api/v1/projects/{projectId}/classification-tasks/{taskId}` | Admin/Owner/Collaborator; editable project | updated task DTO |
| 6.2 | `POST /api/v1/projects/{projectId}/classification-tasks/{taskId}/label-set-versions` | Admin/Owner/Collaborator; creates immutable version | 201 label set DTO |
| 6.2 | `GET /api/v1/projects/{projectId}/classification-tasks/{taskId}/label-set-versions/{versionId}` | Admin or project member | label set DTO with labels |
| 6.2 | `POST /api/v1/models` | Administrator; creates Draft model version | 201 model DTO |
| 6.2 | `POST /api/v1/models/{modelId}/artifacts` (multipart or JSON upload reference plus file) | Administrator; size/format limit; server computes SHA-256 | 201 artifact DTO |
| 6.2 | `POST /api/v1/models/{modelId}/validate` | Administrator; verifies artifacts and calls Python compatibility check | model DTO `Validated` |
| 6.2 | `POST /api/v1/models/{modelId}/activate` | Administrator; requires Validated | model DTO `Active` |
| 6.2 | `POST /api/v1/models/{modelId}/deprecate` / `revoke` | Administrator; state rules | model DTO |
| 6.2 | `GET /api/v1/models`, `GET /api/v1/models/{modelId}` | Authenticated; active/public models visible to researchers; full details for Admin | model DTOs |
| 6.4 | `POST /api/v1/projects/{projectId}/datasets/{datasetId}/versions/{versionNumber}/classification-runs` | Admin/Owner/Collaborator; Published non-empty version; project status rule; task/model compatible | 202 run DTO + `Location` |
| 6.4 | `GET .../classification-runs` | Admin or project member | paged run summaries |
| 6.4 | `GET .../classification-runs/{runId}` | Admin or project member | run DTO with metadata and summary |
| 6.4 | `GET .../classification-runs/{runId}/predictions` | Admin or project member; ordered by `documentOrder` | paged prediction DTOs |
| 6.5 | `POST /api/v1/projects/{projectId}/classification-tasks/{taskId}/annotations` | Admin/Owner/Collaborator; document/version/hash validation | 201 annotation DTO |
| 6.5 | `GET /api/v1/projects/{projectId}/classification-tasks/{taskId}/annotations` | Admin or project member; filter by dataset version, split, status | paged annotation DTOs |
| 6.5 | `PATCH /api/v1/projects/{projectId}/classification-tasks/{taskId}/annotations/{annotationId}` | Admin/Owner/Collaborator; label/split updates | annotation DTO |
| 6.6 | `POST /api/v1/projects/{projectId}/classification-evaluations` | Admin/Owner/Collaborator; run Completed; labeled test split; compatibility and leakage checks | 201 evaluation DTO or async if large |
| 6.6 | `GET /api/v1/projects/{projectId}/classification-evaluations` and `.../{evaluationId}` | Admin or project member | paged summaries / full metrics DTO |

Route consistency: runs are nested under dataset versions as in Phase 5, keeping dataset
resolution and authorization shared. Tasks and evaluations are project-scoped because they
span dataset versions. Model endpoints are global; project-level visibility rules are
documented and tested. No existing route changes.

### 11.2 Create classification run example

`POST /api/v1/projects/{projectId}/datasets/{datasetId}/versions/{versionNumber}/classification-runs`

```json
{
  "taskId": "c1b0a9d2-1f2e-4a5b-9c3d-7e8f9a0b1c2d",
  "labelSetVersionId": null,
  "modelId": "d2c1b0a9-3e4f-5a6b-8c7d-9e0f1a2b3c4d",
  "options": {
    "preprocessing": {
      "mode": "phase5-normalization",
      "normalization": {
        "digitPolicy": "preserve",
        "removeDiacritics": false,
        "whitespaceMode": "collapse",
        "removeTatweel": false
      }
    },
    "inference": {
      "seed": null
    }
  }
}
```

Notes: `labelSetVersionId` defaults to the task's current label-set version and is resolved
to a concrete id in the snapshot. `options` is optional; defaults are resolved and stored
explicitly. Option names must match `PersianNlpOptions`. Unknown fields are rejected (400).

Response `202 Accepted`:

```json
{
  "id": "e3d2c1b0-4f5a-6b7c-8d9e-0f1a2b3c4d5e",
  "projectId": "1111...",
  "datasetId": "2222...",
  "datasetVersionId": "3333...",
  "datasetVersionNumber": 1,
  "taskId": "c1b0...",
  "labelSetVersionId": "aabb...",
  "modelId": "d2c1...",
  "modelName": "persian-baseline-logreg",
  "modelVersion": "1.0.0",
  "configurationHash": "64-lowercase-hex",
  "status": "Pending",
  "inputCount": 1200,
  "completedCount": 0,
  "failedCount": 0,
  "createdAtUtc": "2026-12-29T10:00:00Z",
  "startedAtUtc": null,
  "completedAtUtc": null,
  "failedAtUtc": null,
  "errorCode": null,
  "errorMessage": null
}
```

Creation validation errors: invalid ids/body -> 400 `validation.failed`; not a member or
wrong role -> 403; missing project/dataset/version/task/model -> 404 (do not reveal another
project's resource); version not Published, empty, project frozen, incompatible model/task,
model not Active, active duplicate -> 409 `resource.conflict`; unsupported adapter or
task kind -> 400 or 409 with a specific safe error code.

### 11.3 Prediction result DTO example

```json
{
  "documentId": "4444...",
  "externalId": "doc-17",
  "textHash": "sha256-hex",
  "documentOrder": 17,
  "status": "Completed",
  "predictedLabel": "positive",
  "scores": { "negative": 0.07, "positive": 0.93 },
  "scoreSchemaVersion": "1.0.0",
  "modelId": "d2c1...",
  "failureCode": null,
  "failureMessage": null
}
```

Pagination follows `PagedResult<T>` in `Shared.Contracts` with `items`, `page`, `pageSize`,
`totalCount`. Results are ordered by `documentOrder`. Full text is never returned or
stored in prediction rows.

## 12. Python service architecture and contracts

### 12.1 Module layout

Add a classification package isolated from the existing NLP package and routes:

```
services/ai-service/app/
  classification/
    __init__.py
    version.py              # CLASSIFICATION_PIPELINE_VERSION, ADAPTER/contract versions
    schemas.py              # Pydantic request/response models with extra="forbid"
    registry.py             # adapter registry keyed by (adapter_key, adapter_version)
    artifacts.py            # safe root resolution, key pattern, SHA-256 verification
    loader.py               # path resolution, checksum, lazy cache, LRU eviction
    contracts.py            # adapter protocol dataclasses
    adapters/
      __init__.py
      base.py               # ClassificationModelAdapter protocol
      linear_tfidf.py       # Phase 6.3 baseline (TF-IDF + logistic regression / linear SVM)
  api/v1/routes/
    classification.py       # authenticated batch endpoint(s)
  schemas/
    classification.py       # public request/response models if not in classification/schemas.py
```

The existing `app/nlp` package is not refactored. Classification adapters may call
`PersianNlpPipeline` through an explicit preprocessing option, but the HTTP layer does not
combine NLP normalization implicitly. The router mounts classification routes under the
existing `/api/v1` group so the service-key dependency, correlation ID and error handlers
apply unchanged.

Configuration additions (all `AI_` prefixed, validated at startup):

- `model_artifact_root`: read-only directory containing model artifacts. Required if
  classification is enabled; validated canonical path.
- `classification_enabled`: default true; when false routes return a stable unavailable
  error and readiness can report classification state.
- `classification_max_batch_items` and `classification_max_batch_characters`: bounded by
  and defaulted from existing batch limits, with validation.
- `classification_max_loaded_models`: bounded LRU capacity (e.g. 4 default).
- `classification_inference_timeout_seconds`: per-request soft limit; CPU-bound work runs in
  a bounded thread pool (no blocking of the event loop).
- `classification_max_concurrency`: semaphore limit for concurrent inference requests, fair
  to CPU cores.
- `classification_model_load_timeout_seconds` if adapters need it.
No secret, document text or artifact path is logged. Existing auth settings and key behavior
apply unchanged.

### 12.2 Lifecycle and resource limits

- Startup creates the app, settings, artifact root resolver and adapter registry; it does
  not load model binaries. Readiness remains the Phase 5 pipeline check plus classification
  configuration validity (no model artifact check on every readiness call).
- On an inference request: validate batch size/characters and field schemas, resolve adapter,
  resolve and verify artifacts under the root (checksum), load into bounded cache, run
  inference in a worker thread, validate outputs with Pydantic and return.
- If model loading fails or checksum differs, return a structured error and a stable code.
  Do not retry loading in a tight loop; negative-cache briefly or allow admin retry.
- CPU-first: a single process, bounded threads. Future GPU adapters check device
  availability in `load` and fall back or fail with a clear error; never require a GPU.
- Request models enforce maximum text size, batch count, label count and artifact count.
  Responses include only scores, labels, metadata and safe error fields, never input text.

### 12.3 Inference request example

`POST /api/v1/classification/predict` with `Authorization: Bearer <service key>`:

```json
{
  "contractVersion": 1,
  "classificationPipelineVersion": "classification-1.0.0",
  "runId": "e3d2c1b0-4f5a-6b7c-8d9e-0f1a2b3c4d5e",
  "snapshotHash": "64-lowercase-hex",
  "configurationHash": "64-lowercase-hex",
  "task": {
    "taskId": "c1b0a9d2-1f2e-4a5b-9c3d-7e8f9a0b1c2d",
    "labelSetVersionId": "aabb...",
    "taskKind": "single_label",
    "labelSetHash": "64-lowercase-hex",
    "labels": ["negative", "positive"]
  },
  "model": {
    "modelId": "d2c1b0a9-3e4f-5a6b-8c7d-9e0f1a2b3c4d",
    "modelName": "persian-baseline-logreg",
    "modelVersion": "1.0.0",
    "modelFamily": "tfidf_logistic_regression",
    "adapterKey": "sklearn-linear-v1",
    "adapterVersion": "1",
    "configuration": { "C": 1.0, "maxFeatures": 20000 },
    "artifacts": [
      {
        "artifactId": "66de...",
        "role": "primary",
        "format": "skops",
        "storageKey": "models/d2c1/9f8e....skops",
        "sha256": "64-lowercase-hex",
        "sizeBytes": 123456
      }
    ]
  },
  "preprocessing": {
    "mode": "phase5-normalization",
    "pipelineVersion": "persian_standard-1.0.0",
    "normalization": {
      "whitespaceMode": "collapse",
      "digitPolicy": "preserve",
      "removeDiacritics": false,
      "removeTatweel": false,
      "removePunctuation": false,
      "removeStopWords": false,
      "lowercaseEnglish": false
    }
  },
  "inference": { "seed": null, "topK": null },
  "items": [
    {
      "itemId": "1",
      "documentId": "4444...",
      "documentOrder": 1,
      "textHash": "64-lowercase-hex",
      "text": "متن فارسی نمونه"
    }
  ]
}
```

`topK` is reserved and must be null/omitted or rejected in the first release; `scores`
always returns all label codes. The adapter configuration is validated against the
adapter's schema; unsupported configuration fields return 422.

### 12.4 Inference response example

```json
{
  "contractVersion": 1,
  "classificationPipelineVersion": "classification-1.0.0",
  "runId": "e3d2...",
  "snapshotHash": "64-lowercase-hex",
  "configurationHash": "64-lowercase-hex",
  "model": {
    "modelId": "d2c1...",
    "adapterKey": "sklearn-linear-v1",
    "adapterVersion": "1",
    "artifactChecksums": ["64-lowercase-hex"]
  },
  "runtime": {
    "serviceVersion": "0.1.0",
    "pythonVersion": "3.12.x",
    "libraries": { "numpy": "x.y", "scikit-learn": "x.y", "hazm": "0.12.1" }
  },
  "items": [
    {
      "itemId": "1",
      "documentId": "4444...",
      "documentOrder": 1,
      "textHash": "64-lowercase-hex",
      "status": "Completed",
      "predictedLabel": "positive",
      "scores": { "negative": 0.07, "positive": 0.93 }
    }
  ]
}
```

Response rules: one item per request item, same order and ids; `scores` keys equal the
request label codes exactly with finite numbers in [0, 1]; for single-label tasks, the sum
of scores is within a documented tolerance (e.g. 1e-4) of 1.0 and `predictedLabel` is the
maximum score label (ties resolved by label-set order and validated by .NET); no NaN or
infinity; unknown extra fields are rejected. .NET verifies all these rules before
persistence. Python error responses use the existing error envelope with stable codes:
`request.validation_failed`, `request.too_large`, `auth.unauthorized`,
`classification.not_configured`, `classification.adapter_unavailable`,
`classification.model_not_found`, `classification.model_integrity_failed`,
`classification.inference_failed`. Errors never echo document text or paths.

### 12.5 Artifact access and future object storage

For the initial local deployment, the .NET API and Python service share a read-only model
artifact volume: .NET writes through `IModelArtifactStorage`, Python reads the same keys
through a read-only mount configured by `AI_MODEL_ARTIFACT_ROOT`. The request includes a
relative storage key that Python validates against the generated pattern and the root;
checksum verification is mandatory even on a shared volume. If a future deployment uses
object storage, the adapter loader obtains bytes through an explicit resolver approved by
the service configuration, and the request contract only gains an optional resolved
location; the snapshot model/checksum fields stay unchanged. No new broker or service is
introduced.

## 13. Model evaluation design

Evaluation is separate from inference. It compares persisted predictions of a completed
classification run with ground-truth annotations for the same dataset version, task and
label-set version. Evaluation never calls Python and never changes predictions.

### 13.1 Metrics

For single-label evaluation (first release):

- Confusion matrix: rows = true label, columns = predicted label, ordered by label-set
  order. Persisted per class metrics plus matrix edges (true positives, false positives,
  false negatives, support).
- Overall metrics: accuracy = correct / evaluated. Precision, recall and F1 per class:
  `precision_c = TP_c / (TP_c + FP_c)`, `recall_c = TP_c / (TP_c + FN_c)`,
  `F1_c = 2 * precision_c * recall_c / (precision_c + recall_c)`. Zero denominators are
  reported as null with explicit support/count fields, not as misleading zeros; the API
  documents the rule.
- Averaging: macro (unweighted mean over classes with support or all classes - define and
  test: include all label-set classes and report count of classes), micro (global TP/FP/FN),
  weighted (mean weighted by class support). Weighted accuracy is accuracy.
- Support: label-set class count (predicted or true counts in details), true label support
  per class, evaluated document count, skipped count with reason categories (unlabeled,
  non-test split, failed prediction, missing annotation).
- Multi-label metrics (future): per-label precision/recall/F1, micro/macro/weighted,
  Hamming loss, subset accuracy, with explicit threshold configuration; schema can store
  the same metric rows but is not populated in Phase 6 first release.

Metric computation should be a deterministic pure function in the .NET Application/Domain
layer over persisted predictions and frozen annotation snapshots, with unit tests against
hand-computed confusion matrices and edge cases (missing class, binary, three classes, zero
support, all wrong). The Python evaluation runner remains for NLP pipeline QA; it can later
gain a classification benchmark, but it must not be the runtime source of stored
platform metrics. This avoids a second backend dependency and makes stored results
auditable.

### 13.2 Train / validation / test separation and leakage prevention

- Annotation `Split` is required to evaluate. The first standard evaluation requires
  `Split = Test` for every included annotation; `Train`, `Validation` and `Unassigned`
  documents are excluded and reported as skipped reasons, never silently counted.
- If a task has no Test labels, evaluation fails with a clear validation error (no
  zero-metric report).
- A model version may record a `TrainingSnapshot` containing dataset version id, the
  document hash set or snapshot id of training documents, label-set version id and split
  policy. Evaluation refuses when any evaluated Test document id+text hash overlaps the
  recorded training set, when the training snapshot is missing for a newly trained model
  (policy configurable for imported external models with explicit warning), or when the
  model was trained on a different label-set version.
- Evaluation uses the same published dataset version snapshot as the prediction run; the
  document set and prediction set are fixed at evaluation time, and an annotation snapshot
  hash is stored. If annotations or predictions changed, a new evaluation is required.
- Evaluation does not accept user-supplied labels inline. It reads annotations from the
  database for the specified task/label-set/dataset version and requires project
  authorization. Unlabeled documents cannot be evaluated.
- Predictions with status Failed are excluded and reported; the prediction run normally
  reaches Completed only with all predictions valid.

### 13.3 Evaluation endpoint example

`POST /api/v1/projects/{projectId}/classification-evaluations`

```json
{
  "classificationRunId": "e3d2c1b0-4f5a-6b7c-8d9e-0f1a2b3c4d5e",
  "taskId": "c1b0a9d2-1f2e-4a5b-9c3d-7e8f9a0b1c2d",
  "labelSetVersionId": "aabb...",
  "split": "Test"
}
```

Response example:

```json
{
  "id": "f4e3d2c1-5a6b-7c8d-9e0f-1a2b3c4d5e6f",
  "classificationRunId": "e3d2...",
  "taskId": "c1b0...",
  "labelSetVersionId": "aabb...",
  "datasetId": "2222...",
  "datasetVersionId": "3333...",
  "modelId": "d2c1...",
  "split": "Test",
  "status": "Completed",
  "evaluatedCount": 300,
  "skippedCount": 12,
  "labelSetHash": "64-lowercase-hex",
  "annotationSnapshotHash": "64-lowercase-hex",
  "metrics": {
    "accuracy": 0.91,
    "macroPrecision": 0.90,
    "macroRecall": 0.89,
    "macroF1": 0.895,
    "microPrecision": 0.91,
    "microRecall": 0.91,
    "microF1": 0.91,
    "weightedPrecision": 0.912,
    "weightedRecall": 0.91,
    "weightedF1": 0.911
  },
  "classes": [
    {
      "label": "negative",
      "support": 140,
      "precision": 0.93,
      "recall": 0.88,
      "f1": 0.905,
      "truePositives": 123,
      "falsePositives": 9,
      "falseNegatives": 17
    },
    {
      "label": "positive",
      "support": 160,
      "precision": 0.89,
      "recall": 0.94,
      "f1": 0.914,
      "truePositives": 150,
      "falsePositives": 10,
      "falseNegatives": 10
    }
  ],
  "confusionMatrix": {
    "labels": ["negative", "positive"],
    "rows": [[123, 17], [9, 151]]
  }
}
```

### 13.4 Data model and API

Use the two evaluation tables from Section 10 (`classification_evaluations`,
`classification_evaluation_class_metrics`) instead of extending the legacy
`evaluation_runs` row. `evaluation_runs` stays untouched for compatibility. Confusion
matrix is stored as JSONB or computed from persisted cell counts; class metric rows store
TP/FP/FN/support/precision/recall/F1 so queries and model comparison do not parse JSON.
Evaluation records are immutable once Completed. Model comparison is a query over
evaluation rows filtered by task/label-set/dataset version, not a new table.

## 14. Security and data integrity

| Concern | Control |
|---|---|
| Project-level authorization | Reuse JWT auth, project membership and roles. New classification operations in a central access-rules type. Every handler loads project/dataset/task/model with authorization before any write. Return 404 for resources outside the user's project. |
| Dataset access control | Runs only on Published versions; project status policy enforced in one place; dataset content snapshots verified by revision and hashes. |
| Annotation integrity | Only project members with write roles can annotate; annotation must reference a label code of the pinned label-set version and the current document hash; edits recorded with actor and timestamp. |
| Model artifact integrity | Server-generated keys, size/format allowlist, SHA-256 computed on upload, stored in DB, verified by Python on every load and echoed in responses. Artifacts immutable per model version; activation requires successful compatibility check. |
| Unsafe model formats | Raw pickle/joblib deserialization is prohibited because it executes arbitrary code. Phase 6.3 baseline uses a safe format (for example `skops` for scikit-learn artifacts or ONNX; simple JSON parameters if no extra dependency is chosen). Format allowlist is explicit. |
| Input validation | Strict DTOs with unknown fields rejected, id/format checks, pagination bounds, task/label-set compatibility, batch item and character limits, max model artifact count. |
| Output validation | Strict schema, item count/order/id/hash echo, label codes, finite scores in [0,1], single-label sum tolerance, predicted label consistency, runtime metadata echo. Any violation fails the run before persistence. |
| Resource exhaustion | Bounded document chunks, batch limits, inference semaphore, bounded model cache, HTTP timeouts, retries bounded, max artifact size, PostgreSQL short transactions, lease duration validation. |
| Model loading failures | Isolated in adapter/loader; process stays up; request returns a stable safe error; readiness does not load models; repeated failures do not loop. |
| Sensitive content in logs | Never log document text, tokens, model artifact content or secrets. Log run ids, document ids/orders, counts, status, safe error codes, correlation ids. Safe messages never include URLs, stack traces, text or secret values. |
| Reproducibility | Immutable snapshots with hashes, pinned label-set versions, artifact checksums, runtime metadata, lease fencing, idempotent upserts, immutable evaluations. |
| Worker concurrency and stale execution | Copy Phase 5 pattern: `FOR UPDATE SKIP LOCKED`, PostgreSQL clock, lease generation fencing token checked on every write; stale workers cannot write results, metadata, completion or failure. |
| Evaluation leakage | Explicit Test split required, training snapshot overlap check, label-set version equality, no evaluation from unlabeled data, deterministic annotation snapshot hash. |
| Service-to-service auth | Reuse Bearer service key with constant-time comparison; no user JWT accepted by Python; no database credentials in Python. |
| Configuration/secrets | Environment variables and user secrets only; no secrets in appsettings, Git, logs, errors or snapshots. New options validated at startup. |

## 15. Reuse of Phase 1-5 components without modification

The following existing components should be reused as-is; Phase 6 adds new modules instead
of rewriting them:

1. **Authentication and users**: JWT access tokens, rotating refresh tokens, role seeding,
   user management, current-user abstraction. No changes.
2. **Project authorization**: projects, memberships, roles, project lifecycle and soft
   delete. Classification adds activities and access rules in its own module using the
   same helpers, without altering existing handlers.
3. **Dataset model**: `Dataset`, `DatasetVersion`, `DatasetDocument`, Published
   immutability, `ContentRevision`, document hashing, document limits, listing and paging,
   validation runs and dataset assets. Classification reads Published versions and
   snapshots document ids/hashes; it never mutates dataset tables.
4. **Phase 5 `AnalysisRun` pipeline**: entities, repositories, worker, processor, M2
   metrics validator, endpoints, DTOs, failure codes, migrations and tests. No table or
   route change. Its lease-fencing algorithm is the reference for classification.
5. **Worker infrastructure pattern**: `AnalysisRunWorker`/`AnalysisRunProcessor` shape,
   options validation and hosted service registration style. Classification uses a new
   worker/options section rather than editing the analysis worker.
6. **PostgreSQL and EF Core conventions**: one `ZabanLabDbContext`, snake_case migrations,
   string enums, `jsonb`, timestamptz, additive migrations, dedicated test database and
   `PostgresApiFactory` test anchoring.
7. **Error and HTTP conventions**: error middleware, JSON error envelope, correlation ID,
   pagination `PagedResult`, OpenAPI grouping, rate limiting.
8. **Python service foundation**: FastAPI app factory, settings with `AI_` prefix and
   `SecretStr`, constant-time service key auth, correlation middleware, error handlers,
   logging conventions, readiness/health endpoints, Dockerfile and `uv` dependency
   management.
9. **Python NLP pipeline**: pure-Python `PersianNlpPipeline`, version constants and
   options schema. Classification can call it as an explicit preprocessing step; it is not
   forked or coupled to adapters.
10. **HTTP client conventions**: `PersianNlpClient` timeout/retry/contract-validation
    pattern is the model for the new classification client. The legacy `IAiServiceClient`
    remains unused and unchanged.
11. **Storage conventions**: `IFileStorage`/`LocalFileStorage` security patterns and
    `StorageOptions` validation are reused conceptually for a new artifact storage
    abstraction; dataset asset storage itself is unchanged.
12. **Evaluation runner and corpus**: Phase 5.5 `evaluation/` structure, versioned corpus
    and stdlib-only runner conventions guide future classification benchmarks; the runner
    is not repurposed for runtime metrics.
13. **Existing placeholders**: `AiModel` is extended additively, not replaced.
    `EvaluationRun` and `TextAnalysisRecord` are left untouched; no existing migration is
    rewritten.

## 16. Architectural decisions and trade-offs

**ADR-601 - Separate classification run aggregate.**
Decision: new `ClassificationRun`, input, prediction and evaluation tables and a new
processor/worker; no extension of `AnalysisRun`.
Context: Phase 5 results are fixed text statistics; classification needs labels, score
maps and task/model compatibility.
Consequence: no regression risk for Phase 5; some lease-queue code is repeated; both
pipelines share conventions and can later share a helper without schema change.
Alternative rejected: one generic "AI job" table with JSONB results; it hides integrity
constraints and couples unrelated lifecycles.

**ADR-602 - Extend `AiModel` as model-version registry.**
Decision: add registry columns and a `model_artifacts` table to the existing placeholder.
Context: `AiModel` already has unique (`Name`, `Version`) and no production usage.
Consequence: additive migration; one model row equals one model version; future deployments
remain a separate concept.

**ADR-603 - Artifacts outside PostgreSQL and Git.**
Decision: `IModelArtifactStorage`; local filesystem first, object storage later; checksum
verification on load.
Context: model binaries are large and must be reproducible and auditable.
Consequence: deployment needs a shared read-only artifact root for Python now; backups must
include artifacts; metadata alone is not sufficient to run a model.

**ADR-604 - Adapters live in Python only.**
Decision: Python adapter protocol and registry; .NET has an HTTP client and strict response
validator.
Context: inference dependencies and binary loading belong in the Python service; Python
stays stateless.
Consequence: adding a model family is a Python adapter plus registry entry and model
metadata; no .NET deploy contract change.

**ADR-605 - Task-scoped immutable label-set versions.**
Decision: labels belong to versioned label sets; annotations and runs pin a version.
Context: labels change over time and scientific comparison needs exact taxonomies.
Consequence: no in-place label edits; UI/API creates a new version; storage grows slightly.

**ADR-606 - Explicit Test split and leakage guards.**
Decision: evaluation requires labeled Test split, records snapshot hashes and checks
overlap with recorded training data.
Context: supervised evaluation is meaningless or misleading on training data/unlabeled data.
Consequence: models need training metadata; imported models may require an explicit policy
flag; evaluation can refuse with clear reasons.

**ADR-607 - Deterministic metrics computed in .NET.**
Decision: pure deterministic metric function over persisted predictions and annotations;
Python runner remains for offline model development.
Context: ASP.NET Core is the source of truth and metrics must be auditable without an extra
service call.
Consequence: metric rules must be documented and tested identically wherever Python
benchmarks are used; no new inference dependency for evaluation.

**ADR-608 - No message broker, no PostgreSQL access from Python.**
Decision: keep the in-process PostgreSQL-leased worker and synchronous stateless inference
HTTP calls.
Context: current scale and architecture already work with bounded batches and leases.
Consequence: simpler operations; future scale can run multiple worker processes safely due
to `SKIP LOCKED` and lease fencing.

**ADR-609 - Safe artifact formats; no raw pickle.**
Decision: prohibit raw joblib/pickle deserialization of uploaded artifacts by default;
use safe serialization (skops/ONNX/JSON) for the baseline.
Context: pickle deserialization executes arbitrary code; model artifacts are uploads.
Consequence: Phase 6.3 dependency decision is constrained to safe libraries; legacy
joblib files, if ever allowed, require an explicit trusted admin policy and are not part of
the first release.

**ADR-610 - Full score map stored as JSONB, predictions normalized.**
Decision: store one row per document with label code, JSONB label-to-score map and schema
version; top-K derived by clients.
Context: label-set versions bound the score map size; prediction queries stay simple.
Consequence: schema changes in score maps require a schema version; score validation occurs
before persistence.

## 17. Risks and open questions

Key risks and mitigations are detailed in the roadmap. Product-owner decisions needed
before implementation starts:

1. Should classification tasks be project-scoped only, or also support global templates
   copied into a project? This design recommends project-scoped first.
2. Is multi-label required in the first usable release, or can schema-only preparation
   ship first? This design recommends single-label runtime first.
3. Who can upload and activate models: Administrator only, or a new Model Manager role /
   project-scoped model owners? This design recommends Administrator only in 6.2.
4. Are all users allowed to see all Active public models, or only models explicitly shared
   with a project? This design recommends public active models plus full visibility for
   administrators.
5. Which artifact formats are approved for the baseline (skops, ONNX, custom JSON)?
   Recommendation: pick one safe native format in 6.3 and add ONNX later only if needed.
6. Who owns train/validation/test split assignment: annotators or project owner? Should
   split changes after model registration be blocked? Recommendation: split change allowed
   only with new label-set version or explicit audit event, and blocked for evaluation
   snapshots.
7. Should evaluation be synchronous (201) or asynchronous for large corpora? Recommendation:
   synchronous for initial bounded datasets, convert to background job if evaluation time
   exceeds request limits.
8. What is the retention policy for model artifacts and runs? Recommendation: keep artifacts
   while referenced; deletion only after explicit admin archival and no FK references.
9. Is GPU support needed in Phase 6? Recommendation: no; keep adapter device abstraction
   but CPU baseline first.
10. Do we need model calibration or thresholds for binary decisions? Recommendation:
    store full scores; add explicit thresholds only with a later task/version schema.

## Appendix A - Proposed classification failure and error codes

Stored run failure codes (safe strings, prefix `classification.`):

- `classification.external_service_failed`
- `classification.contract_mismatch`
- `classification.invalid_configuration`
- `classification.invalid_metadata`
- `classification.input_changed`
- `classification.result_integrity_failed`
- `classification.model_integrity_failed`
- `classification.processing_failed`

Creation/validation errors use existing `validation.failed`, `resource.conflict`,
`auth`/`forbidden`, `not_found` patterns plus specific safe details. Python internal codes:
`classification.not_configured`, `classification.adapter_unavailable`,
`classification.model_not_found`, `classification.model_integrity_failed`,
`classification.inference_failed`, `request.validation_failed`, `request.too_large`.
Messages never include document text, tokens, paths, URLs, stack traces or secrets.

## Appendix B - Future code areas (not created by this design)

- Domain: `src/ZabanLab.Domain/Modules/Classification/` (task, label set, annotation, run,
  prediction, evaluation entities and rules), `src/ZabanLab.Domain/Modules/AiModels/`
  extensions.
- Application: `src/ZabanLab.Application/Modules/Classification/` (commands, queries,
  validators, DTOs, snapshot builder/validator, metric evaluator, repository contracts,
  artifact storage contract), `Modules/AiModels/` registry handlers.
- Infrastructure: EF configurations and repositories, migrations, `LocalModelArtifactStorage`,
  `ClassificationHttpClient`, `ClassificationRunProcessor`, `ClassificationRunWorker`,
  `ClassificationWorkerOptions` and validator, DI registration.
- API: `Endpoints/ClassificationTaskEndpoints.cs`, `ModelRegistryEndpoints.cs`,
  `ClassificationRunEndpoints.cs`, `ClassificationEvaluationEndpoints.cs`.
- Python: `app/classification/` packages, `app/api/v1/routes/classification.py`, schemas,
  settings additions, tests under `services/ai-service/tests/`.
- Tests: unit tests for domain rules, snapshots, validators, metric math; PostgreSQL
  integration tests for task/label/registry/run lease/fencing/prediction/evaluation;
  API endpoint tests with a fake classifier and one real-Python opt-in test; Python unit
  and API tests with a fake adapter and a tiny generated artifact (never a committed model
  binary).
