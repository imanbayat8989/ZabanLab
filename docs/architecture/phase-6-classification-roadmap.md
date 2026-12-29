# Phase 6 - Classification Engine Implementation Roadmap

Status: design roadmap, not implemented.
Date: 2026-12-29.
Base commit: `755a458ec4e968bd25f13f161ea341c947fee559` (branch `feature/phase-5-persian-nlp`).
Companion document: `phase-6-classification-design.md`.
This roadmap does not change source code, schema, migrations, API contracts, dependencies
or production configuration.

## 1. Rules that apply to every milestone

- Preserve Phase 1-5 behavior and tests. Existing tables, routes, DTOs and migrations are
  not rewritten. `analysis_runs`, `analysis_document_results`, `evaluation_runs` and
  `text_analysis_records` stay valid.
- ASP.NET Core remains the source of truth; Python stays stateless and never accesses
  PostgreSQL. Keep the existing PostgreSQL-leased in-process worker; add no Redis, broker
  or new service.
- No paid external AI API, no mandatory GPU, no mandatory Docker, no model binaries in Git,
  no raw pickle/joblib deserialization.
- Each milestone is a small reviewable delivery with additive migration(s), explicit
  configuration, documentation update and focused tests. Do not combine unrelated
  milestones.
- Security review is part of every milestone: authorization, safe errors, no document text
  or secrets in logs, bounded inputs, artifact integrity, stale-worker fencing.
- Scientific correctness checks are mandatory: immutable snapshots, pinned label-set
  versions, explicit splits, leakage guards, deterministic metrics and documented limits.
- Migrations run only through normal deployment; tests use the dedicated test database.

## 2. Milestone dependencies

```mermaid
flowchart LR
    M61[6.1 Architecture and design] --> M62[6.2 Classification foundation]
    M62 --> M63[6.3 First baseline model]
    M62 --> M65[6.5 Human annotation]
    M62 --> M64[6.4 Classification execution]
    M63 --> M64
    M64 --> M66[6.6 Evaluation and comparison]
    M65 --> M66
```

Recommended implementation order: 6.1 -> 6.2 -> 6.3 -> 6.4 -> 6.5 -> 6.6. Milestone 6.3
(Python baseline adapter and safe model artifact format) can be prototyped in parallel with
the last part of 6.2 once task/label/model contracts are frozen. Milestone 6.5 (annotation)
can also start once task and label-set APIs from 6.2 exist, but 6.6 must wait for both 6.4
and 6.5. No milestone depends on a later one.

## 3. Milestone 6.1 - Architecture and Domain Design

Status: completed by this design (documents only).

- **Objectives:** inspect the real repository, choose the classification domain and
  execution model, define the database and API direction, Python contracts, security model
  and reproducibility rules.
- **Scope:** `phase-6-classification-design.md`, `phase-6-classification-roadmap.md`.
- **Out of scope:** any code, migration, API change, dependency or configuration change.
- **Dependencies:** Phase 5.5 committed baseline.
- **Files/modules:** two new architecture documents only.
- **Database/API/Python changes:** none.
- **Tests:** not applicable; no runtime behavior changed.
- **Acceptance criteria:** documents include current-state findings from the actual code,
  Mermaid diagrams, domain and database design, API and Python examples, adapter and
  reproducibility strategy, security, reuse list, trade-offs, roadmap with per-milestone
  tests and risks, and open product questions.
- **Risks:** design assumptions diverge from product expectations; mitigated by the open
  questions list to resolve before 6.2 implementation.

## 4. Milestone 6.2 - Classification Foundation

- **Objectives:** add project-scoped classification tasks with immutable label-set
  versions; extend `AiModel` into a real model-version registry; add safe model artifact
  storage; expose the foundation APIs.
- **Scope:**
  - Domain module `Classification`: `ClassificationTask`, `LabelSetVersion`,
    `ClassificationLabel`, task/label validation rules and classification access rules.
  - `ClassificationTaskEndpoints` and handlers: create/update/list/get task; create/list/get
    label-set versions; activate/deprecate task.
  - Extend `AiModel` additively: family, task type, adapter key/version, schemas,
    compatibility policy, output label codes, configuration, training snapshot metadata,
    license/provenance, status values `Validated` and `Revoked`.
  - `ModelArtifact`, `IModelArtifactStorage`/`LocalModelArtifactStorage`, `ModelStorage`
    options and startup validation, artifact upload/download admin endpoints and model
    lifecycle endpoints (`validate`, `activate`, `deprecate`, `revoke`).
  - Python compatibility endpoint `POST /api/v1/classification/models/validate` (or a
    minimal adapter info endpoint) that checks supported adapter/format and label metadata
    without loading arbitrary paths.
- **Out of scope:** classification runs, predictions, annotations, evaluation, actual
  baseline classifier training/inference, annotation UI, project-level model sharing beyond
  `IsPublic`, multi-label runtime.
- **Dependencies:** 6.1 decisions; open product questions 1, 3, 4, 5 resolved.
- **Files/modules likely to change:**
  - Domain: new `Modules/Classification/` files; `Modules/AiModels/AiModel.cs`,
    `ModelStatus.cs`, new artifact entity/enums.
  - Application: new `Modules/Classification/` task/label contracts and handlers; new
    `Modules/AiModels/` handlers, DTOs, repository and storage contracts; extend access
    rules helper.
  - Infrastructure: EF configurations and repositories; `LocalModelArtifactStorage`,
    options/validator; DI registration; two additive migrations.
  - API: `Endpoints/ClassificationTaskEndpoints.cs`, `Endpoints/ModelRegistryEndpoints.cs`,
    `Program.cs` mapping, appsettings/`env.example` placeholders (no secrets).
  - Python: classification config additions (artifact root, enabled flag), artifact
    resolver/checksum helper, adapter registry skeleton, validation route and schemas.
  - Docs: `api.md`, `database.md`, `development.md`, `decisions.md` additions.
- **Database changes:** new tables `classification_label_set_versions`,
  `classification_labels`, `model_artifacts`; new `classification_tasks`; additive columns
  and indexes on `ai_models`. No destructive change to existing tables.
- **API changes:** new task/label-set and model-registry endpoints listed in design Section
  11.1; new error codes for task/label validation and model lifecycle conflicts. Existing
  routes untouched.
- **Python changes:** new `app/classification/` package skeleton (`version.py`,
  `schemas.py`, `registry.py`, `artifacts.py`), settings additions, `/api/v1/models/validate`
  route, tests. No new model dependency required yet unless needed for validation.
- **Tests required:** domain tests for task/label versioning validation and permissions;
  handler tests for authorization and conflicts; PostgreSQL integration tests for
  uniqueness (label code, sort order, model name/version, artifact checksum), migrations and
  artifact storage security (path traversal, reparse point, size limit, checksum); API tests
  for status codes and OpenAPI; Python tests for settings validation, invalid paths,
  unsupported formats/adapters and auth. No test uses real user databases or model binaries
  from the internet.
- **Acceptance criteria:** a researcher can create a task, publish immutable label-set
  versions and read them; an administrator can register a model version, upload artifacts
  under limits, see computed SHA-256, validate compatibility and activate/deprecate/revoke
  it; unauthorized roles are denied; artifacts never enter Git or PostgreSQL; all tests
  pass; `dotnet build` has no warnings; OpenAPI documents new routes; no existing test
  changes are required for compatibility.
- **Risks:** permission matrix mistakes; artifact path traversal; extending `AiModel` without
  breaking existing migrations/model snapshot; startup failure when artifact root is missing.
  Mitigation: central policy tests, strict key validation like `LocalFileStorage`, additive
  columns with explicit snapshot update, configuration validation with clear development
  defaults and fail-closed production behavior.

## 5. Milestone 6.3 - First Classification Model

- **Objectives:** deliver the first CPU-only baseline model family (TF-IDF + linear
  classifier), the first real Python adapter, a safe model artifact format, training and
  inference separation, and an artifact lifecycle usable end to end.
- **Scope:**
  - Python adapter `linear_tfidf` implementing the adapter protocol: config validation,
    safe artifact loading with checksum verification, bounded batch prediction, label
    ordering, score normalization, runtime metadata.
  - A training/export tool or script, kept separate from production request modules, that
    trains on an explicitly labeled dataset snapshot (train/validation splits only) and
    exports an immutable, versioned, checksummed artifact using a safe format (candidate:
    `skops`, or a simple versioned JSON/numeric format if avoiding a new dependency). Raw
    pickle/joblib is not accepted.
  - Model activation validation against real artifact metadata; a fixture-generated tiny
    artifact for tests (generated during the test, never committed as a binary).
  - Adapter registry wiring and version constants (`classification-1.0.0`, adapter
    `sklearn-linear-v1` version 1).
- **Out of scope:** SVM/Naive Bayes/transformer adapters, training UI, hyperparameter
  search, GPU training, production classification-run endpoints (6.4), continuous
  retraining, external paid APIs.
- **Dependencies:** 6.2 task/label/model registry APIs and artifact storage; decision on
  approved baseline artifact format and dependencies (open question 5). New Python
  dependencies must be added through the existing `uv` workflow with locked versions and
  documented rationale; no dependency is installed by this design.
- **Files/modules likely to change:** `services/ai-service/app/classification/adapters/`,
  `contracts.py`, `loader.py`, `registry.py`, `version.py`, `pyproject.toml`/`uv.lock`
  (when approved), training/export utility under `services/ai-service/training/` or a
  documented script, tests, `services/ai-service/README.md`, `docs/development.md`.
  .NET changes are limited to activation validation assumptions if the adapter check
  contract needs adjustment (prefer no schema change).
- **Database changes:** none beyond 6.2, unless a model training metadata field was deferred.
- **API changes:** none required for users; model validate/activate endpoints already use
  the adapter check. Error codes for unsupported/invalid model artifacts may be added to
  documented lists.
- **Python changes:** baseline adapter, safe artifact loader, deterministic score handling,
  bounded inference in a worker thread with a concurrency semaphore, runtime metadata
  (library versions), unit and API tests, sample-safe test artifact generation. The Phase 5
  NLP pipeline remains optional preprocessing, invoked only when configured.
- **Tests required:** adapter unit tests with tiny synthetic data and artifacts; checksum
  mismatch and corrupt artifact tests; label-order and score normalization tests including
  tie handling and single-label sum tolerance; unsupported format/adapter tests; API tests
  for batch limits, timeouts, auth and safe errors; determinism tests on a fixed synthetic
  artifact (same metadata/config gives same labels); optional opt-in test against the real
  Python service from .NET if it adds value.
- **Acceptance criteria:** a documented, reproducible training/export procedure produces
  a model version with artifact checksums; the Python service can validate and load that
  artifact through the registry, reject a corrupted checksum, and return schema-valid
  predictions within batch limits; no raw pickle is needed; no model binary is committed;
  tests pass; documentation explains how to create a baseline model locally without paid
  services or a GPU.
- **Risks:** adding heavy ML dependencies (numpy/scikit-learn) increases image size and
  install time; artifact format security; floating-point nondeterminism across library
  versions; model leakage during training. Mitigation: explicit dependency review and lock,
  safe serialization allowlist, runtime version recording and tolerance, training tool
  refuses test-split labels by default and records training snapshot metadata.

## 6. Milestone 6.4 - Classification Execution

- **Objectives:** add asynchronous classification experiments with immutable snapshots,
  PostgreSQL-leased worker execution, persisted predictions and full failure recovery,
  without touching the Phase 5 analysis pipeline.
- **Scope:**
  - Domain `ClassificationRun`, input snapshot rows, `ClassificationPrediction`, lease
    fields and lifecycle rules mirroring Phase 5 semantics.
  - Application snapshot builder/validator, create/query handlers, duplicate-active rule,
    repository contracts, result persistence rules, response validator.
  - Infrastructure EF configurations/migrations, `ClassificationRunRepository` with
    `FOR UPDATE SKIP LOCKED`, PostgreSQL clock and `LeaseGeneration` fencing,
    `ClassificationRunProcessor`, `ClassificationRunWorker`, `ClassificationWorkerOptions`
    with startup validation, `ClassificationHttpClient` typed client, DI.
  - API routes: create/list/get run and list predictions under the dataset version.
  - Python `/api/v1/classification/predict` batch route and full contract validation.
- **Out of scope:** evaluations (6.6), annotation workflow (6.5), training, human review,
  explanations, multi-label runtime, model deployment management.
- **Dependencies:** 6.2 registry/artifacts and 6.3 adapter + artifact format; 6.1 snapshot
  and contract decisions.
- **Files/modules likely to change:** Domain `Modules/Classification/` run, inputs,
  predictions, status/failure codes; Application `Modules/Classification/ClassificationRuns/`
  contracts/handlers/validator/repository interfaces; Infrastructure configurations,
  repositories, processor, worker, options, HTTP client, DI; API
  `Endpoints/ClassificationRunEndpoints.cs` and Program mapping; Python classification
  route/schemas; docs (`api.md`, `database.md`, `development.md`); tests.
- **Database changes:** new tables `classification_runs`, `classification_run_inputs`,
  `classification_predictions`, with the partial unique active index, claim-queue index,
  uniqueness constraints and cascade/restrict FKs; one or more additive migrations.
- **API changes:** the four classification run routes from design Section 11.1, with 202
  plus `Location`, 409 active duplicate/incompatible state, 404 non-published versions,
  pagination and error codes from Appendix A. Existing analysis routes unchanged.
- **Python changes:** authenticated batch endpoint, request/response schemas with strict
  validation, item identity/order preservation, label-set validation, score checks, runtime
  metadata, settings for limits/concurrency/cache, safe errors. No DB access and no
  background worker in Python.
- **Tests required:** unit tests for run creation rules, snapshot canonicalization/hash,
  cross-field response validation (identity echo, label codes, score range/finiteness,
  sum tolerance, predicted-label consistency), batching and failure mapping; PostgreSQL
  integration tests for real row-lock claims, concurrent workers, expired-lease reclaim,
  stale-worker rejection with the same worker id, snapshot immutability, input-changed
  detection, idempotent result upserts, integrity failures, unique constraints and legacy
  recovery behavior; API endpoint tests with a fake classifier and worker; Python API tests
  with fake adapters and a generated test artifact; one opt-in real Python PostgreSQL
  end-to-end test when environment variables are set; regression run of existing Phase 5
  tests.
- **Acceptance criteria:** a researcher creates a run on a Published version, the worker
  completes it, predictions with labels and scores are persisted and returned in document
  order; a crashed/expired worker is reclaimed by another worker, a stale worker cannot
  write; changing content or corrupting snapshots fails closed with the documented safe
  code; active duplicate is rejected; results are deterministic for the same snapshot; all
  Phase 5 tests still pass; no document text appears in logs, errors or prediction rows.
- **Risks:** lease implementation bugs causing stale writes; timeout/retry duplication;
  contract drift between .NET and Python; large batches exhausting memory. Mitigation: copy
  the proven Phase 5 fencing patterns and tests, idempotent snapshot-bound requests, strict
  validators at both ends, bounded batches/chunks/cache/timeouts and explicit concurrency
  tests.

## 7. Milestone 6.5 - Human Annotation and Ground Truth

- **Objectives:** give researchers a controlled workflow to assign ground-truth labels to
  documents for a task and label-set version, with explicit splits and provenance, without
  changing dataset content.
- **Scope:**
  - Domain `ClassificationAnnotation` and `ClassificationAnnotationLabel` with split,
    source, status, annotator/adjudicator, text-hash binding and validation rules.
  - Application handlers for create/list/get/update annotations, bulk-free explicit entry,
    label code validation against the pinned label-set version, document/version/hash
    validation and project authorization.
  - Optional split management action with audit record and rules for changing splits.
  - Inter-annotator agreement (IAA) design and only the subset approved for 6.5: at minimum
    per-document multi-annotator records or an explicit single-annotator workflow. If
    multi-annotator is implemented, compute Cohen's kappa for binary/multi-class single-label
    agreement and report it as a separate query; do not block annotation storage on the IAA
    calculation.
  - Annotation coverage endpoint: counts of labeled/unlabeled/Test-ready documents per
    dataset version and task/label set.
- **Out of scope:** full annotation UI (no frontend in Phase 6), active learning suggestions,
  model-assisted pre-annotation at scale (provenance field prepared; optional later),
  adjudication workflow beyond a clear field if not approved, evaluation metrics (6.6).
- **Dependencies:** 6.2 task/label-set APIs and project authorization; published dataset
  version and document hash access.
- **Files/modules likely to change:** Domain annotation entities/enums/rules; Application
  annotation contracts, handlers, validators, repository interfaces; Infrastructure EF
  configurations, repository, additive migration; API
  `Endpoints/ClassificationAnnotationEndpoints.cs`; docs (`api.md`, `database.md`,
  `development.md`); tests.
- **Database changes:** new tables `classification_annotations` and
  `classification_annotation_labels` with indexes for task/label-set/dataset-version/split
  queries and unique rules; no changes to dataset tables. The uniqueness policy for
  multiple annotators and resolved/adjudicated annotations is decided at the start of 6.5
  and tested against PostgreSQL.
- **API changes:** annotation create/list/get/update routes from design Section 11.1,
  annotation coverage query, and IAA query if approved; strict validation with 400/404/409.
- **Python changes:** none required.
- **Tests required:** domain tests for label membership, hash binding, split transition
  rules, single vs multi-label validation; handler authorization tests; PostgreSQL
  integration tests for unique constraints, transaction/audit behavior, stale hash
  rejection and split-change guard; API tests for status codes and pagination; metric tests
  for IAA if implemented. Evaluation leakage dependency: 6.5 guarantees `Split=Test` labels
  can be queried reliably with an annotation snapshot hash.
- **Acceptance criteria:** a researcher can attach one (or the approved number of) label
  annotations to documents of a Published version for a pinned label-set version, assign
  splits, list and filter annotations with paging, and see coverage counts; invalid label
  codes, wrong-label-set labels, stale text hashes and unauthorized roles are rejected;
  dataset content and existing tables are unchanged; all tests pass.
- **Risks:** ambiguous multi-annotator semantics; split changes leaking test data into
  training; annotation edits invalidating prior evaluation. Mitigation: resolve uniqueness
  policy before coding, record split history/audit and keep evaluation snapshots immutable,
  require test-split annotations for evaluation, reject stale hashes.

## 8. Milestone 6.6 - Evaluation and Comparison

- **Objectives:** evaluate completed classification predictions against labeled Test
  ground truth, persist reproducible metric records, and allow comparison of models and
  experiments for the same task and dataset.
- **Scope:**
  - Domain/Application deterministic evaluation engine for single-label classification:
    confusion matrix, accuracy, per-class precision/recall/F1/support, macro/micro/weighted
    averages, skipped-count reasons and zero-denominator rules.
  - Leakage guards: Test split only, annotation snapshot hash, prediction snapshot hash,
    label-set version equality, training snapshot overlap refusal, run Completed and
    project authorization.
  - Tables `classification_evaluations` and `classification_evaluation_class_metrics`,
    repository, handlers, API endpoints and DTOs.
  - Comparison query over evaluations by task/label-set/dataset version/model, returning
    aligned overall metrics and per-class metrics without a new table.
  - Reproducibility report fields in evaluation DTO and docs (snapshot hashes, model and
    artifact checksums from the run, split filter, counts, metric definitions).
- **Out of scope:** statistical significance tests, bootstrap confidence intervals,
  learning curves, calibration metrics, multi-label metrics runtime, automated model
  selection, frontend charts.
- **Dependencies:** 6.4 completed prediction runs and 6.5 labeled annotations with test
  splits; baseline models from 6.3 for realistic tests.
- **Files/modules likely to change:** Domain evaluation entity/metrics enums; Application
  evaluation metric calculator, contracts, handlers, validators, repository interfaces and
  DTOs; Infrastructure EF configurations, repository, additive migrations; API
  `Endpoints/ClassificationEvaluationEndpoints.cs`; docs (`api.md`, `database.md`,
  `development.md`, metric definitions); tests.
- **Database changes:** new tables `classification_evaluations` and
  `classification_evaluation_class_metrics`; no changes to `evaluation_runs` or existing
  tables.
- **API changes:** create/list/get evaluation routes and comparison query from design
  Sections 11.1 and 13.3; clear validation errors when run not Completed, no Test labels,
  label-set mismatch, stale hashes or training overlap.
- **Python changes:** none required for runtime evaluation. Optional offline evaluation
  script or runner extension for model development belongs under `services/ai-service/`
  and must use the same documented metric definitions; it is not required by this
  milestone's runtime path.
- **Tests required:** pure unit tests for metric math (binary, multi-class, perfect/all
  wrong, zero support, zero predicted class, tie cases, skipped reasons) against hand
  computed values; handler/authorization tests; PostgreSQL integration tests for
  immutability, snapshot hashes, FK restrictions, duplicate/invalid requests, leakage
  guards and comparison queries; API tests for DTO shape/status codes; optional real
  PostgreSQL + Python end-to-end evaluation test with a generated tiny model and labeled
  synthetic data.
- **Acceptance criteria:** a researcher evaluates a completed run against the task's
  labeled Test split and receives accuracy, precision, recall, F1 (macro/micro/weighted),
  per-class metrics, support and confusion matrix; evaluation rejects unlabeled data,
  non-test splits, label-set mismatches, stale snapshots and training overlap; stored
  evaluations are immutable and reproducible; comparison of at least two model runs works;
  all prior tests pass.
- **Risks:** metric formula ambiguity (averaging over classes with zero support/missing
  predicted classes), leakage in split handling, slow evaluation on large corpora.
  Mitigation: freeze metric definitions in tests and docs, compute in a pure bounded
  function with streaming/query aggregation if needed and convert to an async job if
  evaluation exceeds HTTP time limits.

## 9. Testing strategy

Follow existing ZabanLab structure: xUnit unit tests (`tests/ZabanLab.UnitTests`), real
PostgreSQL integration tests (`tests/ZabanLab.IntegrationTests` with the dedicated test
database and `PostgresApiFactory`), API endpoint tests with fake service doubles, Python
pytest tests (`services/ai-service/tests/`), plus the Phase 5.5 `evaluation/` runner for
NLP pipeline quality. Never run tests against a real user database, never commit model
binaries, and never require a live paid service.

### 9.1 Test layers

| Layer | What to cover | Tools/patterns |
|---|---|---|
| Domain unit | Task/label validation, immutability, annotation rules, run lifecycle and lease domain rules, snapshot canonicalization, evaluation math, access-rule matrix. | Existing xUnit domain tests and test doubles style; no DB. |
| Application unit | Handler authorization, validation errors, duplicate detection, snapshot builder/validator, Python response validator with good/bad payloads, metric calculator edge cases. | Existing in-memory repositories and fakes; FluentValidation tests. |
| PostgreSQL integration | Unique constraints and partial active-run index, row-lock claims, concurrent claims, expired lease reclaim, stale-worker fencing with same worker id, input hash/revision mismatch, idempotent upserts, cascade/restrict FK behavior, immutable evaluation, migration applying to a clean test database. | Real Npgsql-backed test database, polling/transaction helpers modeled on Phase 5.4 tests. |
| API endpoint | Route auth, role/status matrix, pagination, 202 + Location, 400/403/404/409 mapping, error codes/messages safe, OpenAPI presence, no text leakage in responses. | `AnalysisPostgresApiFactory`-style factory with worker enabled where needed, fake classifier client, `ApiTestClient` helpers. |
| Cross-service contract | Python request/response Pydantic strictness, echoed ids/hashes/labels, score bounds/finiteness, single-label sum tolerance, error code mapping, batch limits/timeouts. | Python FastAPI TestClient/httpx against fake adapter; .NET validator unit tests with the same fixtures; optional opt-in test against real Python service when env vars are set. |
| Python unit/API | Normalization-independent adapter contract tests, artifact resolver path traversal/reparse/symlink/checksum tests, registry resolution, cache eviction, concurrency limit, request size limits, auth, safe logging/errors, generated tiny artifacts in temp dirs. | pytest, existing `conftest.py` app factory, tmp_path fixtures; no committed model binaries. |
| Reproducibility/regression | Same snapshot and generated deterministic artifact gives same labels; changing artifact checksum/config/label set is rejected; Phase 5 analysis and dataset tests remain unchanged and passing. | Deterministic synthetic fixtures; full existing suites on each milestone. |
| End-to-end (opt-in) | Real PostgreSQL + real ASP.NET API/worker + real Python service with a tiny generated model artifact: create task, register/activate model, create annotation split, run classification, retrieve predictions, evaluate. | Separate opt-in test using environment variables, never run in default CI unless configured; mirrors Phase 5 real-Python test pattern. |

### 9.2 Test data and isolation

- Generate synthetic Persian/English documents and tiny model artifacts in tests; do not
  copy real or sensitive corpora into the repository.
- Use fixed seeds for synthetic data and assert labels deterministically; compare scores
  with a documented tolerance, not exact floats.
- Clean up model artifact test roots and temp files; keep artifact roots outside the
  project tree in tests.
- Integration tests use the dedicated test database; migrations are verified there only.
- Negative tests are mandatory for authorization (including cross-project access), path
  traversal, oversized payloads, malformed JSON/unknown fields, stale hashes, corrupted
  artifacts, response contract violations and lease loss.

### 9.3 Quality gates per milestone

- `dotnet build` of the solution has zero warnings and zero errors.
- `dotnet test` for unit and integration projects passes; Python `pytest` passes; the
  Phase 5.5 evaluation runner still reports its acceptance pass.
- `dotnet ef migrations has-pending-model-changes` reports no pending changes (or the
  milestone's migration is present and the model snapshot matches).
- OpenAPI and architecture docs are updated; no secrets or binaries in the diff;
  `git diff --check` passes.
- No existing API contract breaks; existing tests need no weakening.

## 10. Cross-cutting risks and mitigations

| Risk | Impact | Mitigation |
|---|---|---|
| Scope creep into training platform, transformers or UI | Milestones delay; architecture becomes coupled | Keep each milestone scope explicit; adapter boundary for future families; no frontend or training orchestration in Phase 6 milestones. |
| Breaking Phase 5 analysis behavior | Existing users and tests fail | No changes to `analysis_runs`/`AnalysisDocumentResult` or phase 5 routes; separate classification worker; run full existing suites each milestone. |
| Artifact integrity or unsafe deserialization | Arbitrary code execution or wrong model results | Server-generated keys, checksum verification on upload and load, no raw pickle/joblib, allowlisted safe format, admin-only upload, bounded size, immutable artifacts. |
| Path traversal or shared-volume escape in Python | Reading arbitrary files | Canonical root, strict key pattern, reject symlinks/reparse points/absolute or `..` paths, checksum verification, tests for each rejection path. |
| Lease/fencing defect in new worker | Duplicate or stale writes | Copy the proven Phase 5 claim and fencing design and its real-PostgreSQL tests, including same-worker-id double-claim and expired lease scenarios. |
| Contract drift between .NET and Python | Failed runs or bad predictions persisted | Strict Pydantic models with `extra=forbid`, strict .NET DTOs/validators, echoed ids/hashes/labels, shared version constants, contract fixture tests, opt-in real end-to-end test. |
| Leakage of train/validation into evaluation | Invalid scientific conclusions | Explicit Test split requirement, training snapshot overlap check, label-set version check, immutable snapshots and hashes. |
| Silent metric ambiguity | Wrong comparisons | Freeze metric formulas, averaging rules, zero-support rules in docs and tests; tie handling documented. |
| Resource exhaustion (large corpus, large model, concurrency) | OOM, slow requests, worker starvation | Bounded chunks/batches/chars, inference semaphore, model LRU cache, per-request timeouts, artifact size limits, startup validation, short DB transactions. |
| Sensitive dataset text or secrets in logs/errors | Privacy/security incident | Never log text, tokens, artifacts or secrets; safe stable error messages; tests assert no text in responses/log fixtures; review every log statement. |
| Configuration drift between API and Python artifact roots | Model not found or wrong file loaded | Explicit documented shared-root contract in development/deployment docs, startup validation, checksum mismatch fails closed; already covered by integration test. |
| Migration conflicts or model snapshot drift | Failed deployment | Additive migrations, EF pending-changes gate, clean test DB migration test, no rewriting existing migrations. |
| Authorization mistakes (cross-project access) | Data exposure | Central classification access rules, handler-level membership checks, 404 for out-of-project resources, full role/status matrix tests. |

## 11. Deferred and explicitly out-of-scope capabilities

These are valid future directions and must remain possible through the adapter, model,
task and evaluation contracts, but are not implemented in Phase 6 milestones:

- Deep-learning and transformer adapters, fine-tuning workflows, GPU scheduling and model
  serving clusters.
- Multi-label runtime, label hierarchies, span/sequence labelling and other task families.
- Automated training orchestration, hyperparameter search, experiment tracking beyond stored
  runs/evaluations, learning curves and active learning.
- Human-in-the-loop review UI, explanation/attribution methods, confidence calibration and
  thresholds as first-class feature.
- Object storage implementation, multi-region artifact replication, model deployment
  registry and external paid inference providers.
- Dataset annotation import formats beyond explicit API entry unless later approved.
- Frontend pages and charts, statistical significance tests, bootstrap intervals,
  calibration metrics and drift monitoring.
- Redis, Kafka, Celery or any new message broker. The PostgreSQL-leased worker model is
  retained unless a future measured need justifies otherwise.

## 12. Decisions required before starting 6.2

Resolve these product-owner questions (full list with recommendations in design Section 17):

1. Task ownership: project-scoped only vs global templates.
2. Multi-label runtime timing vs schema-only preparation.
3. Model upload/activation permission model (recommend Administrator only initially).
4. Model visibility across projects (`IsPublic` active models vs explicit sharing).
5. Approved baseline artifact format and new Python dependencies.
6. Who assigns train/validation/test splits and how split changes are governed.
7. Synchronous vs asynchronous evaluation for large corpora.
8. Artifact and run retention/deletion policy.
9. GPU requirement in Phase 6 (recommend none).
10. Need for thresholds/calibration in the first release.

Status of this design: DESIGN COMPLETE - READY FOR REVIEW.
No source code, migration, dependency, API contract or production configuration was
changed. No tests were run as part of this design task. Only the two Phase 6 architecture
documents were created.
