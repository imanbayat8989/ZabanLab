# Phase 4 - Research Dataset and Corpus Management Design

Status: **design proposal only**. No Phase 4 source code, migration, test or project file exists yet.
This document waits for review and explicit approval before implementation.

Design date: 2026-12-23. Revision 2: 2026-12-24. This revision refines authorization, versioning, file-storage security, lifecycle and corpus boundaries after review of the Phase 3 implementation. It replaces the matching sections of Revision 1.
Revision 2.1: 2026-12-24. Adds the approved `PUT .../documents/{documentId}` Draft document update endpoint, activity type and tests.

## 0. Project state inspected before design

- Branch: `feature/phase-3-research-workflow`.
- Working tree: clean.
- Latest commit: `0fd9cff docs(readme): record phase 3 verification`.
- Remote: `origin https://github.com/imanbayat8989/ZabanLab.git` is configured. Nothing was pushed.
- Build: 0 warnings, 0 errors. Tests: 204 passed (144 unit, 60 integration) with PostgreSQL.
- Migrations: `InitialCreate`, `AddAuthenticationAndProjectDetails`, `AddProjectCollaboration`.
- No dataset, corpus or file-storage code exists today. `EvaluationRun.DatasetName` is only a legacy string field.

## 1. Scope, goals and non-goals

### Goals

1. Create and manage research datasets inside a research project.
2. Store Persian text documents in versioned corpus snapshots.
3. Keep dataset metadata and provenance at dataset and version level.
4. Store uploaded source files outside PostgreSQL behind a storage interface.
5. Reuse project membership and project roles for dataset authorization.
6. Validate metadata, corpus content and stored-file integrity before publishing.
7. Keep an immutable dataset activity history and soft delete history.
8. Enforce dataset and version lifecycle states with explicit transitions.
9. Leave a clean path for a future Python/FastAPI service and object storage.

### Non-goals for Phase 4

- No AI model execution, NLP algorithms, embeddings, tokenization or language detection.
- No automatic parsing, row extraction or import of CSV, JSONL, TSV, TXT, JSON or archive assets into documents in Phase 4. These files are stored as source assets only (Section 7).
- No frontend, background job queue, virus scanner or object-storage SDK.
- No binary files in PostgreSQL. PostgreSQL stores metadata and text documents only.
- No new NuGet packages.
- No dataset-level review workflow and no change to Phase 3 project review rules.
- No restore or physical purge endpoint for soft-deleted datasets in Phase 4.

## 2. Proposed architecture

### 2.1 New module, same layers

Add a new `Datasets` module beside `Projects`:

```
Domain/Modules/Datasets/
  Dataset.cs, DatasetVersion.cs, DatasetDocument.cs, DatasetAsset.cs
  DatasetValidationRun.cs, DatasetValidationIssue.cs, DatasetActivity.cs
  DatasetStatus.cs, DatasetVersionStatus.cs, DatasetAssetType.cs
  ValidationSeverity.cs, ValidationRunStatus.cs, DatasetActivityType.cs
  DatasetAccessRules.cs, DatasetValidationCodes.cs

Application/Modules/Datasets/
  Contracts: repository and storage interfaces, DTOs, filter records
  Datasets/: Create, Get, List, Update, Delete, Deprecate, Archive
  Versions/: List, Create, Get, Update, Discard, Publish
  Documents/: List, Get, AddBatch, Remove
  Assets/: List, Upload, Download, Remove
  Validation/: Run, ListRuns, GetRun
  Activity/: GetDatasetActivity
  Audit/: ListDeletedDatasets

Infrastructure/
  Persistence/Configurations/: Dataset, DatasetVersion, DatasetDocument,
    DatasetAsset, DatasetValidationRun, DatasetValidationIssue, DatasetActivity
  Persistence/Repositories/: DatasetRepository, DatasetVersionRepository,
    DatasetDocumentRepository, DatasetAssetRepository,
    DatasetValidationRepository, DatasetActivityRepository
  Storage/: LocalFileStorage, StorageOptions
  (DI registration of storage, repositories and validator scan stays automatic)

Api/Endpoints/
  DatasetEndpoints.cs, DatasetVersionEndpoints.cs, DatasetDocumentEndpoints.cs,
  DatasetAssetEndpoints.cs, DatasetValidationEndpoints.cs,
  DatasetActivityEndpoints.cs, DatasetAuditEndpoints.cs
```

Existing layers keep their direction: `Domain <- Application <- Infrastructure <- Api`.
`Datasets` is one module in the monolith, with its own tables and repositories.

### 2.2 Relationship with Projects

- A dataset belongs to exactly one `ResearchProject`.
- Dataset authorization derives from project membership and project role. There is no separate dataset membership table.
- Dataset handlers reuse the existing `IResearchProjectRepository`, `IProjectMemberRepository`, project role resolution and `IProjectWorkflowExecutor`.
- The Datasets module depends on Projects contracts. Projects does not depend on Datasets.
- All dataset write operations run inside `IProjectWorkflowExecutor.ExecuteWithProjectLockAsync(projectId, ...)`. This serializes them with membership changes, project submission, project delete and other dataset writes on the same project. No second locking primitive is added.
- Reads use normal repository queries and do not take the project lock.
- Existing `ProjectAccessRules` and `ProjectPermission` stay unchanged, so Phase 3 tests and behavior stay intact. A new pure `DatasetAccessRules` applies dataset-specific rules on top of the resolved project role and project status.

### 2.3 Storage boundary

`IFileStorage` lives in `Application/Common/Abstractions` because it is an infrastructure capability, not a dataset rule. Phase 4 provides one local provider. The database stores storage metadata (`StorageProvider`, `StorageKey`, hash, size) and never file bytes. Section 9 defines the interface and flow.

### 2.4 No new dependencies

- Hashing uses built-in `System.Security.Cryptography.SHA256`.
- Upload uses framework `IFormFile` and streaming.
- Local files use `System.IO`.
- No S3, MinIO, Azure, CSV parser or queue package is added.

## 3. Domain model

### 3.1 Entity overview

```
ResearchProject 1 --- * Dataset 1 --- * DatasetVersion 1 --- * DatasetDocument
                                     |                    |--- * DatasetAsset
                                     |                    |--- * DatasetValidationRun 1 --- * DatasetValidationIssue
                                     |--- * DatasetActivity
```

Relationship cardinalities:

- `ResearchProject` 1 to 0..* `Dataset`. A dataset belongs to exactly one project. A project with no datasets is valid.
- `Dataset` 1 to 1..* `DatasetVersion`. Creating a dataset creates version 1. Every dataset always has at least one version row, including discarded versions.
- `DatasetVersion` 1 to 0..* `DatasetDocument` and 1 to 0..* `DatasetAsset`. A published version has at least one document; a draft may have none.
- `DatasetVersion` 1 to 0..* `DatasetValidationRun`; each run 1 to 0..* `DatasetValidationIssue` (at most 500 stored issues per run).
- `Dataset` 1 to 0..* `DatasetActivity`. Activity rows belong to the dataset, not to one version.

Entity boundaries:

- `Dataset` represents the research collection. It holds collection identity and lifecycle status. It is owned by its project.
- `DatasetVersion` represents one version of the collection: either an editable `Draft` or an immutable `Published` snapshot. It holds version provenance and `ContentRevision`.
- `DatasetDocument` represents one individual text record inside one version. It is never created automatically from an uploaded file in Phase 4.
- `DatasetAsset` represents an original uploaded source file inside one version. The bytes live outside PostgreSQL behind `IFileStorage`; the row holds metadata and an internal storage key.
- `Corpus` is not a separate entity. The corpus of a version is its documents plus its source assets. There is no extra hierarchy and no separate corpus table.
- `DatasetActivity` is a separate append-only audit table. The existing project activity feed is not changed.

### 3.2 Enums

| Enum | Values | Meaning |
|---|---|---|
| `DatasetStatus` | `Draft`, `Active`, `Deprecated`, `Archived` | Dataset lifecycle. Soft delete is separate (`IsDeleted`). |
| `DatasetVersionStatus` | `Draft`, `Published`, `Discarded` | Draft is editable; Published and Discarded are immutable. |
| `DatasetAssetType` | `CorpusFile`, `MetadataFile`, `Documentation`, `Archive`, `Other` | Purpose of an uploaded source file. |
| `ValidationRunStatus` | `Passed`, `Failed` | Result of one validation run. |
| `ValidationSeverity` | `Error`, `Warning` | Error blocks publish; warning informs. |
| `DatasetActivityType` | `DatasetCreated`, `DatasetUpdated`, `DatasetStatusChanged`, `DatasetDeleted`, `VersionCreated`, `VersionMetadataUpdated`, `VersionPublished`, `VersionDiscarded`, `DocumentsAdded`, `DocumentUpdated`, `DocumentRemoved`, `AssetUploaded`, `AssetRemoved`, `ValidationPassed`, `ValidationFailed` | Audit event type stored as string. |

### 3.3 Dataset properties and validation

`Dataset` derives from `AuditableEntity` (Guid version 7 id, created/updated stamps filled by persistence).

| Property | Type / rule |
|---|---|
| `Id` | Guid, primary key |
| `ProjectId` | Guid, required, FK to `research_projects` |
| `Name` | Required, trimmed, 1..200 characters. Unique per project among live datasets. |
| `Description` | Optional, trimmed, max 2000 characters |
| `LanguageCode` | Required, normalized lower-case tag such as `fa` or `fa-IR`, max 16 characters, simple BCP-47-like pattern; default `fa` |
| `Status` | `DatasetStatus`, starts `Draft` |
| `LatestVersionNumber` | int, starts 0; incremented under project lock when a version is allocated; never decreased, so discarded version numbers are never reused |
| `IsDeleted`, `DeletedAtUtc`, `DeletedByUserId` | Soft-delete fields, same pattern as `ResearchProject` |
| Audit columns | `CreatedAtUtc`, `CreatedBy`, `UpdatedAtUtc`, `UpdatedBy` |

Domain methods: `Create`, `UpdateMetadata(name, description, languageCode)`, `AllocateNextVersionNumber()`, `MarkActive()`, `Deprecate()`, `Archive()`, `MarkDeleted(atUtc, byUserId)`. Status methods throw `DomainException` for invalid transitions. `UpdateMetadata` returns whether any stored value changed. `MarkActive` is called only by the first successful publish. An `Archived` dataset rejects metadata, version and content mutations; soft delete is still allowed from any non-deleted status. A `Deprecated` dataset rejects metadata, version and content writes; only archive and soft delete remain. A deleted dataset rejects every mutation. Metadata edit is allowed only in `Draft` or `Active`.

Ownership: a dataset is owned by its project. There is no `Dataset.OwnerId` and no parallel membership model. The project owner is accountable for the dataset; the creator is recorded in `CreatedBy` and in `DatasetActivity.ActorUserId`. Creation requires project Owner, Collaborator or Administrator permission.

### 3.4 DatasetVersion properties and validation

`DatasetVersion` derives from `AuditableEntity`.

| Property | Type / rule |
|---|---|
| `Id` | Guid, primary key |
| `DatasetId` | Guid, required, FK to `datasets` |
| `VersionNumber` | int >= 1; unique per dataset; allocated from a monotonic sequence; a discarded version number is never reused |
| `Status` | `DatasetVersionStatus`, starts `Draft` |
| `Description` | Optional change notes, max 2000 characters |
| `Source` | Optional while draft, required to pass validation; max 2000 characters |
| `License` | Optional while draft, required to pass validation; max 100 characters |
| `SourceUrl` | Optional; when present must be an absolute `http` or `https` URL, max 500 characters |
| `Citation` | Optional, max 1000 characters |
| `ContentRevision` | int >= 1; starts at 1 and increases by exactly 1 only for committed content changes defined in Section 6.2; unchanged by validation, publish, discard, dataset metadata or activity writes |
| `PublishedAtUtc`, `PublishedByUserId` | Set on publish; immutable afterwards |
| `DiscardedAtUtc` | Set when a draft is discarded |
| Audit columns | Standard auditable columns |

Domain methods: `CreateDraft(datasetId, versionNumber, description, source, license, sourceUrl, citation)`, `UpdateMetadata(...)`, `RegisterContentChange()`, `MarkPublished(atUtc, byUserId)`, `MarkDiscarded(atUtc)`. `UpdateMetadata` calls `RegisterContentChange` only when a trimmed value changed. `RegisterContentChange` (for document or asset changes) and status changes require `Draft`; Published and Discarded versions reject every mutation. There is no unpublish, reopen or edit path for a Published version. A correction or enrichment always creates a new version.

### 3.5 DatasetDocument properties and validation

`DatasetDocument` derives from `AuditableEntity`.

| Property | Type / rule |
|---|---|
| `Id` | Guid, primary key |
| `DatasetVersionId` | Guid, required, FK to `dataset_versions` |
| `ExternalId` | Optional source identifier, trimmed, 1..100 characters; unique per version when present |
| `Title` | Optional, trimmed, max 300 characters |
| `Text` | Required, not empty or whitespace-only, max 100,000 UTF-16 characters; stored without normalization or trimming |
| `CharacterCount` | int, computed as `Text.Length` |
| `TextHash` | `varchar(64)`, lowercase SHA-256 hex of UTF-8 bytes of `Text` |

Important data rule: the domain never applies Unicode normalization, Arabic/Persian letter mapping, ZWNJ removal or HTML stripping. Persian text, half-spaces (U+200C) and mixed characters are stored exactly as supplied. Only validation reports suspicious content; it does not rewrite it. Documents are added only to a `Draft` version through the JSON batch endpoint, updated only while the parent version is `Draft` through `PUT .../documents/{documentId}`, and removed only from a `Draft` version (hard delete of the draft row, with an activity entry). `DatasetDocument.Update(externalId, title, text)` replaces the editable fields, validates them again and recalculates `CharacterCount` and `TextHash`; the handler checks that the version is Draft and calls `RegisterContentChange()` exactly once for each successful update. Published versions are immutable. Uploading a CSV, JSONL, TXT or other asset never creates, changes or removes a `DatasetDocument` in Phase 4.

### 3.6 DatasetAsset properties and validation

`DatasetAsset` derives from `AuditableEntity`.

| Property | Type / rule |
|---|---|
| `Id` | Guid, primary key |
| `DatasetVersionId` | Guid, required, FK to `dataset_versions` |
| `AssetType` | `DatasetAssetType` |
| `FileName` | Sanitized display name only (basename), 1..255 characters |
| `ContentType` | Canonical content type derived from the validated extension and signature, max 100 characters; the client-supplied content type is not trusted |
| `SizeBytes` | long > 0; also bounded by upload configuration |
| `Sha256Hash` | lowercase SHA-256 hex, 64 characters, computed while streaming upload |
| `StorageProvider` | Provider name such as `local`, max 32 characters |
| `StorageKey` | Server-generated opaque key in the form `assets/{yyyy}/{MM}/{guid:N}{ext}`, max 500 characters; never returned by API or exposed in errors or logs |

User file names never become paths. Storage keys are generated by the storage provider, include no user text, and cannot contain `..` or absolute paths. Assets are added/removed only on a `Draft` version. Removal hard-deletes the metadata row and attempts file deletion after the DB commit. Published assets are immutable and downloadable by authorized readers. Assets of a `Discarded` version, an `Archived` dataset or a soft-deleted dataset stay in the database and in storage. There is no asset-level soft-delete flag; only a future dataset purge may remove retained files.

### 3.7 DatasetValidationRun and DatasetValidationIssue

`DatasetValidationRun` derives from `Entity` and is immutable after creation.

| Property | Type / rule |
|---|---|
| `Id` | Guid, primary key |
| `DatasetVersionId` | Guid, required, FK to `dataset_versions` |
| `Status` | `ValidationRunStatus` derived from issue errors |
| `ContentRevision` | Draft version revision that was validated |
| `RunNumber` | int >= 1; monotonic per version, assigned under the project lock; the latest run is the one with the highest `RunNumber`; unique per version |
| `DocumentCount`, `AssetCount` | Snapshot counts at run time |
| `TotalCharacterCount` | long snapshot |
| `ErrorCount`, `WarningCount` | Actual totals, even when the stored issue list is capped |
| `IsTruncated` | True when more than 500 issues existed |
| `RunAtUtc` | UTC timestamp |
| `RunByUserId` | User who ran validation |

`DatasetValidationIssue` derives from `Entity`: `Id`, `ValidationRunId`, `Severity`, `Code` (max 64), `Message` (max 500), optional `DocumentId` and `AssetId`. At most 500 issues are stored per run; counts always reflect all issues.

Each run binds one `DatasetVersionId` to the exact `ContentRevision` that was checked. Runs stay immutable when the draft later changes or is discarded. The latest run for a version is defined in Section 6.3.

### 3.8 DatasetActivity

`DatasetActivity` derives from `Entity` and is immutable: `Id`, `DatasetId` (FK cascade), `ActorUserId` (FK `users`, `SET NULL`), `Type`, `Summary` (max 500), `CreatedAtUtc`. Summaries are short human-readable text with dataset name, version number, counts or status only. They never contain document text, file bytes, storage keys, signed URLs or secrets.

## 4. Authorization (revised)

Every dataset route requires a bearer token. Dataset access combines three inputs: global platform role, project membership role, and resource state. Resource rules run inside handlers. Phase 3 rules in `ProjectAccessRules`, `ProjectPermission` and all existing project endpoints stay unchanged.

### 4.1 Global roles and project roles

| Concept | Where it lives | What it does | Dataset access it grants by itself |
|---|---|---|---|
| Global `Administrator` | Identity role claim and `AspNetUserRoles` | Platform administration, user management, all projects | Yes. Full dataset access as the Administrator actor, including `includeDeleted` audit reads. Membership is not required. |
| Global `Researcher` | Identity role claim | Creates projects (Phase 3) | No. Needs a project role such as Owner or Collaborator. A non-member Researcher gets 403. |
| Global `Reviewer` | Identity role claim | Reviewer pool for assignments and `GET /reviews/mine` | No. Needs a project `Reviewer` membership. A global Reviewer who is not a project member gets 403 on every dataset route, including Published content and metadata. |
| Project `Owner` | `ResearchProject.OwnerId` and the immutable owner `project_members` row | Owns one project | Yes, all dataset actions except administrator audit paths. Ownership cannot be transferred, removed or demoted in Phase 3. |
| Project `Collaborator` | `project_members.Role = Collaborator` | Edits project and dataset content | Yes for reading, creating and editing dataset content and running validation; no publish, lifecycle, soft delete or audit. |
| Project `Reviewer` | `project_members.Role = Reviewer` | Reviews one project | Read-only access to live dataset metadata, versions, documents, assets, validation reports and activity, including Draft and Discarded history. No writes. |
| Project `Viewer` | `project_members.Role = Viewer` | Read-only project access | Read-only access to dataset metadata, activity and Published versions, documents, assets and validation reports. No Draft or Discarded content and no writes. |

Phase 3 membership rules still apply when a member is added or changed: project `Reviewer` needs global `Reviewer`, project `Collaborator` needs global `Researcher` or `Administrator`, and `Viewer` needs any active account. Those assignment rules are not changed.

Effective dataset actor resolution:

1. The user must be authenticated (`RequireAuthenticatedUser`); otherwise 401.
2. `isAdministrator = ProjectAuthorization.IsAdministrator(currentUser)`.
3. A global Administrator is the Administrator actor and gets full dataset access. No project role is needed.
4. Otherwise resolve `role` with `ProjectAuthorization.ResolveRole(project, userId, membership)`: `Owner` when `project.OwnerId == userId`, else the live membership role. No role means no dataset access.
5. `DatasetAccessRules` receives only `isAdministrator`, the resolved `ProjectRole?`, the operation and resource states. It has no global Reviewer fallback and does not receive `isGlobalReviewer`.

Important implementation rule: dataset handlers must **not** reuse `ProjectAuthorization.RequirePermission(..., ProjectPermission.View)` for dataset reads. Phase 3 `ProjectAccessRules.HasPermission` allows a non-member global Reviewer to view project metadata. Reusing it for datasets would grant the access this design forbids. Reuse only `RequireAuthenticatedUser`, `IsAdministrator`, `FindMembershipAsync` and `ResolveRole`, then apply `DatasetAccessRules`.

Global roles do not create project membership. Dataset handlers also do not re-query the identity store for a project Reviewer member on each request; existing membership validation and review decision checks remain the Phase 3 checks. If a global role is later removed, project membership remains until the owner removes or changes it (listed in Section 16).

### 4.2 Final permission matrix

Matrix shows role permission before resource-state checks. `yes` means the role allows the action when the project, dataset and version are in a valid state. State conflicts return 409; role denials return 403; missing or soft-deleted resources on normal routes return 404. Reviewer access is read-only.

| Operation | Admin | Owner | Collaborator | Project Reviewer member | Project Viewer member | Global Reviewer non-member | Global Researcher non-member |
|---|---|---|---|---|---|---|---|
| List live datasets and read live dataset metadata | yes | yes | yes | yes | yes | no (403) | no (403) |
| Read dataset activity and audit history | yes | yes | yes | yes | yes | no (403) | no (403) |
| Read Draft or Discarded version metadata | yes | yes | yes | yes | no (403) | no | no |
| Read Published version metadata | yes | yes | yes | yes | yes | no | no |
| Read Draft or Discarded validation reports, issue lists and counts | yes | yes | yes | yes | no (403) | no | no |
| Read Published validation reports, issue lists and counts | yes | yes | yes | yes | yes | no | no |
| List Draft or Discarded document summaries and read their text | yes | yes | yes | yes (read-only) | no (403) | no | no |
| List Published document summaries and read Published document text | yes | yes | yes | yes | yes | no | no |
| List Draft or Discarded raw-asset metadata and download their source-file bytes | yes | yes | yes | yes (read-only) | no (403) | no | no |
| List Published raw-asset metadata and download Published source-file bytes | yes | yes | yes | yes | yes | no | no |
| `includeDeleted=true` on dataset, version, document, asset, validation or activity reads, including raw-file download | yes (audit only) | no (403) | no (403) | no (403) | no (403) | no (403) | no (403) |
| `GET /api/v1/datasets/deleted` | yes | no (403) | no (403) | no (403) | no (403) | no (403) | no (403) |
| Create dataset | yes | yes | yes | no (403) | no (403) | no | no |
| Update dataset metadata (`name`, `description`, `languageCode`) | yes | yes | yes | no | no | no | no |
| Create a new Draft version | yes | yes | yes | no | no | no | no |
| Update Draft version metadata | yes | yes | yes | no | no | no | no |
| Add, update or remove Draft documents | yes | yes | yes | no | no | no | no |
| Upload or remove Draft assets | yes | yes | yes | no | no | no | no |
| Run validation on a Draft version | yes | yes | yes | no | no | no | no |
| Discard a Draft version | yes | yes | yes | no | no | no | no |
| Publish a Draft version | yes | yes | no (403) | no | no | no | no |
| Deprecate dataset | yes | yes | no | no | no | no | no |
| Archive dataset | yes | yes | no | no | no | no | no |
| Soft delete dataset | yes | yes | no | no | no | no | no |

Matrix notes:

- **Raw assets** means listed asset metadata plus the original file bytes. There is no separate raw path or storage-key download. Download always uses the authorized `/assets/{assetId}/download` route and then opens the stored object by internal key.
- **Draft or Discarded documents and raw assets** are visible read-only to a project Reviewer member and to Owner, Collaborator and Admin. Viewer receives 403 for a direct Draft or Discarded version or child request. List endpoints silently omit Draft and Discarded versions from a Viewer's result set. Discarded content is immutable history retained for audit; it is not part of the published data.
- **Published documents, assets and validation reports** are visible to every project member and Admin, including Viewer. Global non-members still receive 403.
- **Audit history** is readable by every live project member and Admin. Activity summaries never contain document text, file bytes, storage keys or secrets. Only Admin can read soft-deleted records with `includeDeleted=true` or list deleted datasets. Admin audit can read dataset metadata, version metadata, document text, validation reports and download retained raw files of a soft-deleted dataset.
- **Soft-deleted dataset** is hidden from Owner, Collaborator, Reviewer and Viewer (404 on normal routes; absent from lists). Admin access requires `includeDeleted=true`, except `GET /datasets/deleted` which lists only datasets with `IsDeleted = true`. Datasets hidden only by a soft-deleted project are not in that list; Admin nested audit reads can load them with `includeDeleted=true`.
- A non-member of any global role, or any other user without a project role, receives 403 after the live project is found. If the project or dataset does not exist or is soft-deleted on a normal route, the result is 404.

### 4.3 Project lifecycle guard for dataset writes

Every dataset write (create dataset, update dataset metadata, create version, edit draft metadata, add/remove document or asset, run validation, discard draft, publish, deprecate, archive, soft delete) requires a live project with status `Draft`, `Active` or `ChangesRequested`. If the project is `UnderReview`, `Approved` or `Archived`, the write returns 409. Dataset reads remain allowed in those states. This protects the evidence under review without changing Phase 3 submit or review rules.

| Project status | Dataset writes | Dataset reads | Consistency with Phase 3 |
|---|---|---|---|
| `Draft` | allowed | allowed | Phase 3 allows project content edits in Draft. |
| `Active` | allowed | allowed | Phase 3 allows project content edits in Active. |
| `ChangesRequested` | allowed | allowed | Phase 3 allows project edits so the owner can address review comments and resubmit. |
| `UnderReview` | 409 | allowed | Phase 3 project content is read-only under review. A dataset Draft may exist when the project is submitted; submission is not blocked, and the Draft is frozen until withdrawal, changes requested, or archive. |
| `Approved` | 409 | allowed | Phase 3 project content is read-only when approved. Approved is not directly reversible in Phase 3, so dataset content stays frozen. |
| `Archived` | 409 | allowed | Phase 3 project is terminal and read-only. Datasets keep their current status and are frozen. |
| Soft-deleted project | 404 on normal routes; no writes | 404 on normal routes; Admin nested audit reads with `includeDeleted=true` | Phase 3 project soft delete is unchanged. It hides datasets without changing dataset rows or status. |

Additional consistency rules:

- Project submission does not check dataset drafts in Phase 3. This design does not add such a check. If the reviewer requests changes, dataset writes work again in `ChangesRequested`; after resubmission they freeze again.
- Project delete is a Phase 3 project operation, not a dataset write. It keeps its existing rules. It hides all datasets of that project; it does not mark `Dataset.IsDeleted`, discard drafts or change dataset status. Admin audit can still read hidden datasets with `includeDeleted=true`.
- Dataset soft delete still returns 409 while the project is `UnderReview`, `Approved` or `Archived`, even though a project owner can soft-delete a project under the existing Phase 3 rules. Project deletion and dataset deletion are different operations.
- Every dataset write also requires the dataset to be live (`IsDeleted = false`) and, for version operations, the version and dataset states defined in Section 5.

### 4.4 Rule placement

- `DatasetAccessRules` in Domain is pure over the effective actor (`isAdministrator` plus resolved `ProjectRole?`), operation, dataset status and version status. It has no global Reviewer fallback and no dependency on identity-store lookups.
- It provides `CanWriteInProjectStatus(ProjectStatus)`, `CanReadVersion(DatasetVersionStatus, ProjectRole?, bool isAdministrator)` and permission checks for metadata, Draft content, Published content, validation reports, raw assets, audit history and each write action.
- Handlers perform this sequence: authenticate; for a write, open `ExecuteWithProjectLockAsync(projectId, ...)`; load the live project; load the dataset and version using IDs scoped to their parent; resolve membership and role; compute `isAdministrator`; call `DatasetAccessRules`; check project, dataset and version states; run domain behavior; add activity; save inside one transaction. Reads use normal repository queries and no project lock.
- `includeDeleted=true` checks administrator status first. Only the admin audit path calls repository methods that use `IgnoreQueryFilters()`. A non-admin request with `includeDeleted=true` returns 403 even if the resource is live.
- Route policy stays `RequireAuthorization()`; resource rules stay in handlers. No new value is added to Phase 3 `ProjectPermission`, and no Phase 3 route or rule is changed.
- Order of errors: 401 for no valid token; 403 for a role or admin-audit denial; 404 for a missing or soft-deleted resource on a normal route; 409 for a role-allowed action blocked by project, dataset or version state.

## 5. Dataset and version lifecycle (revised)

Lifecycle rules apply only when the project is live and writable (`Draft`, `Active` or `ChangesRequested`, Section 4.3). Project review does not change dataset status; it freezes dataset writes. Soft deletion is separate from dataset status.

### 5.1 Dataset status transitions

```
Draft --publish first version--> Active --deprecate--> Deprecated
  |                                |                       |
  +---------archive----------------+--------archive--------+--> Archived
```

`Archived` is terminal. `Deprecated` has no route back to `Active` or `Draft`. Soft delete is orthogonal and can be applied from any status.

| From | To | Trigger | Allowed role | Conditions and side effects |
|---|---|---|---|---|
| `Draft` | `Active` | Publish the first version | Owner, Admin | Publish gate in Section 6.3 passes. Dataset becomes `Active` in the same transaction as the version publish. Activity records `VersionPublished` and `DatasetStatusChanged`. |
| `Active` | `Active` | Publish a later version | Owner, Admin | Publish gate passes. Dataset status does not change. Activity records `VersionPublished` only. |
| `Active` | `Deprecated` | `POST .../deprecate` | Owner, Admin | No Draft version may exist; otherwise 409. Existing Published versions stay readable and downloadable. New versions, metadata edits and content writes become 409. Activity records `DatasetStatusChanged`. |
| `Draft` | `Archived` | `POST .../archive` | Owner, Admin | If a Draft version exists, it becomes `Discarded` in the same transaction. Dataset becomes read-only. |
| `Active` | `Archived` | `POST .../archive` | Owner, Admin | If a Draft version exists, it becomes `Discarded` in the same transaction. Published versions are unchanged. Dataset becomes read-only. |
| `Deprecated` | `Archived` | `POST .../archive` | Owner, Admin | No Draft can exist in `Deprecated`. Published versions are unchanged. Dataset becomes read-only. |
| `Draft`, `Active`, `Deprecated`, `Archived` | same status, hidden | `DELETE .../datasets/{datasetId}` | Owner, Admin | Soft delete sets `IsDeleted`, `DeletedAtUtc`, `DeletedByUserId` and records `DatasetDeleted`. Status, versions, documents, assets, validation runs and files stay. Normal routes return 404. |

Disallowed dataset transitions (409):

- `Draft -> Deprecated` (no Published version exists to deprecate).
- `Deprecated -> Active` and `Deprecated -> Draft`. Deprecated datasets are not reopened in Phase 4.
- `Archived -> Draft`, `Archived -> Active`, `Archived -> Deprecated`. Archived datasets are not reopened in Phase 4.
- `Active -> Draft` or any move back to `Draft`.
- Any change from a soft-deleted dataset, and any lifecycle write while the project is not writable.
- There is no reopen endpoint and no domain method to reopen `Deprecated` or `Archived` datasets. Reopening would need a future explicit design with its own authorization, audit and transition rules.

Other dataset rules:

- Metadata edit (`name`, `description`, `languageCode`) is allowed only in `Draft` or `Active` by Owner, Collaborator or Admin. It is blocked in `Deprecated` and `Archived` with 409.
- A `Draft` dataset with no Draft version after discarding version 1 can create a new Draft version with the next number. It stays `Draft` until the first publish.
- `Deprecated` is read-only for metadata, version, document, asset, validation, publish and discard operations. Only archive and soft delete remain available. Published versions remain readable and downloadable to permitted readers.
- `Archived` is read-only for every content and lifecycle action except soft delete. Published versions remain readable for history. A Draft version cannot exist in an archived dataset because archive discards it first.
- Archive side effects run in one transaction: mark the Draft version `Discarded`, set `DiscardedAtUtc` for that version, mark the dataset `Archived`, and write `VersionDiscarded` (if a draft existed) plus `DatasetStatusChanged`. Documents and assets of the discarded draft remain in the database and storage; files are not deleted.
- Soft delete keeps the dataset status as it was. It is not a way to reopen or archive a dataset.

### 5.2 Version status transitions

| From | To | Trigger | Allowed role | Conditions and side effects |
|---|---|---|---|---|
| new | `Draft` | Create dataset (version 1) or `POST .../versions` | Owner, Collaborator, Admin | Dataset is live, project writable, dataset status `Draft` or `Active`, and no other Draft version exists. Version number is allocated from `LatestVersionNumber` under the project lock. New dataset also writes `DatasetCreated`; version creation writes `VersionCreated`. |
| `Draft` | `Published` | `POST .../publish` | Owner, Admin | Project writable; dataset `Draft` or `Active`; version `Draft`; latest validation run is `Passed` with zero errors at the current `ContentRevision`; at least one document. Version becomes immutable. If dataset was `Draft`, it becomes `Active`. Writes `VersionPublished` and, if changed, `DatasetStatusChanged`. |
| `Draft` | `Discarded` | `POST .../discard` | Owner, Collaborator, Admin | Project writable; version `Draft`. Sets `DiscardedAtUtc`; immutable afterwards. Version number stays used forever. Writes `VersionDiscarded`. |
| `Draft` | `Discarded` | Dataset archive | Owner, Admin | Same transaction as dataset archive. Sets `DiscardedAtUtc`; content rows and files are retained. |
| `Published` | none | - | - | Immutable: no metadata, document, asset, validation or status change. No unpublish. A correction needs a new version. |
| `Discarded` | none | - | - | Immutable history. No reopen or reuse of the version number. |

- A new Draft version while a Published version exists is allowed only while the dataset is `Active`. Published versions remain readable while the new Draft is prepared and after later versions are published.
- Publishing a later version sets that version to `Published` and leaves all earlier versions unchanged and readable.
- No document or asset is copied into a new version. Only provenance metadata is prefilled from the latest Published version unless the request supplies values.
- Soft-deleting a dataset does not change version status. Versions stay in the database for audit and are hidden from normal routes.

### 5.3 Project and dataset status interaction summary

| Project status | Dataset writes and all transitions | Dataset reads |
|---|---|---|
| `Draft`, `Active`, `ChangesRequested` | Allowed when the dataset rules above allow them. | Allowed for permitted readers. |
| `UnderReview`, `Approved`, `Archived` | 409, including archive, soft delete and validation. Dataset state is frozen. | Allowed for permitted readers; Admin audit with `includeDeleted=true` for deleted records. |
| Soft-deleted project | 404; no writes. | 404; Admin audit with `includeDeleted=true` only. |

Phase 3 project states and rules are unchanged. `ChangesRequested` allows dataset edits because Phase 3 allows project edits so the owner can address review comments. Project submission is not blocked by an existing dataset Draft; that Draft simply becomes read-only while the project is under review.

## 6. Dataset versioning strategy (revised)

### 6.1 Numbering and immutable Published versions

- Each dataset has a monotonic integer sequence `1, 2, 3, ...` stored in `Dataset.LatestVersionNumber` (starts at 0). Creating a dataset atomically creates version 1 Draft and increments the field to 1. A later version is allocated only inside the project-locked create-version transaction, which reads the dataset, increments the field and inserts the version row before commit.
- A unique index `(DatasetId, VersionNumber)` is the final database guard. The partial unique index on `DatasetId` where `Status = 'Draft'` permits at most one Draft version per dataset.
- Version numbers are allocated only when create-version commits. Input validation, duplicate-name, wrong-state, no-Draft or permission failures happen before allocation or roll back the transaction, so a rejected create does not consume a number.
- Version rows are never hard-deleted by the API. `Discarded` versions stay as rows, archive keeps every version, and dataset soft delete keeps every version. `LatestVersionNumber` never decreases. Therefore a discarded version number is never reused: after discarding version 2, the next created version is 3. Physical project purge is out of Phase 4 scope.
- A `Published` version is immutable. There is no update, delete, unpublish or reopen endpoint. Domain methods reject every mutation when status is `Published`. Documents and assets cannot be added or removed. Validation runs cannot be created for a Published version (409). A correction or enrichment always creates a new Draft version.
- Archiving or soft-deleting a dataset does not mutate Published version rows, documents or assets. It only changes visibility, dataset status or the soft-delete flag. All Published versions stay readable under the visibility rules in Section 4.
- Discarded versions are also immutable and are never reopened. Immutability is enforced by domain rules, handlers and tests, not by a database trigger in Phase 4. Direct database tampering is outside the application trust boundary.

### 6.2 ContentRevision increment rules

`ContentRevision` belongs to one version and starts at 1 when the Draft version is created. It increases by exactly 1 for each committed change below, in the same transaction and under the same project row lock as the change itself. It is not a timestamp and is not shared across versions.

| Action on a Draft version | Increment | Notes |
|---|---|---|
| Create dataset with version 1, or create a new version | starts at 1 | No increment event; new version has its own revision 1 even when docs/assets are absent. |
| Update Draft version metadata (`description`, `source`, `license`, `sourceUrl`, `citation`) | +1 only when a stored value changes | Compare trimmed values. A request that changes nothing leaves the revision unchanged and writes no activity. |
| Add a document batch | +1 per committed batch | One increment for the whole batch of 1..500 documents. A failed batch rolls back all rows and adds 0. |
| Update a document with PUT | +1 per successful update | Draft only; replaces `ExternalId`, `Title` and `Text`, then recomputes `CharacterCount` and `TextHash`. It increments exactly once for each successful update, even when the submitted values are identical. |
| Remove a document | +1 per committed removal | Hard delete of the Draft document row. |
| Upload an asset | +1 when the asset metadata row commits | The file is saved outside the transaction; no increment happens if the DB step rolls back. |
| Remove an asset | +1 when the asset metadata row deletion commits | Storage deletion happens after commit; its result does not change the revision. |
| Run validation | 0 | The run stores the current revision and writes activity; validation never changes content. |
| Publish | 0 | Publish freezes the current revision in the Published version. |
| Discard a Draft version or discard it during archive | 0 | Status transition only; content rows stay attached to the discarded version. |
| Update dataset metadata (`name`, `description`, `languageCode`) | 0 | Dataset metadata is not version content. The required `languageCode` invariant means a dataset edit cannot invalidate a validation result. |
| Write dataset or version activity | 0 | Activity is an audit side effect, not content. |
| Failed or rolled-back operation | 0 | Includes failed upload metadata insert, duplicate external ID conflict, stale publish and validation failure. |

Additional rules:

- The increment and the content mutation happen atomically under `ExecuteWithProjectLockAsync`. A committed change can never occur without its increment, and a rollback reverts both.
- Published and Discarded versions cannot increment `ContentRevision`.
- Validation binds to the pair `(DatasetVersionId, ContentRevision)`. The same revision number in another version is unrelated.

### 6.3 Validation binding and publish gate

- Validation runs only on a `Draft` version while the project is writable. It runs inside `ExecuteWithProjectLockAsync(projectId, ...)`: it reads the version at revision `R`, its documents and assets, and local storage metadata, then stores an immutable `DatasetValidationRun` with `DatasetVersionId`, `ContentRevision = R`, snapshot counts and issues, plus activity, in one transaction.
- Each run gets the next `RunNumber` for its version inside the project-locked transaction (`max(RunNumber) + 1`; unique index is the guard). Runs for one version are serialized, so numbers have no gaps from failed requests and no ties. The **latest** run is the one with the highest `RunNumber`. A newer Failed run makes an older Passed run at the same revision unable to publish; the latest run always decides.
- Publish gate, checked inside one project-locked transaction: caller is Owner or Admin; project is writable; dataset is `Draft` or `Active`; version is `Draft`; a latest run exists; that run has `Status = Passed`, `ErrorCount = 0`, and `ContentRevision == version.ContentRevision`; and the version has at least one document. Then mark the version `Published` (with `PublishedAtUtc` and `PublishedByUserId`), set dataset `Draft` to `Active` when needed, and append activity, all in the same transaction.
- Because validation and publish both run under the same project lock, content cannot change between the publish check and the status change. After any committed content change, the increment makes every earlier validation run stale, so publish returns 409. A new validation must pass at the new revision before publish can succeed.
- A rerun with no content change stores a new run at the same revision. The latest run must be Passed. After publish, the Published version keeps its validation history forever; no new run or content change is allowed on it.
- A failed publish rolls back its own transaction and returns 409 with no content change. Existing validation history and activity remain.

### 6.4 Transactions, locking and concurrency

All dataset writes run through the existing `IProjectWorkflowExecutor.ExecuteWithProjectLockAsync(projectId, ...)`. That executor uses the EF Core execution strategy, clears the change tracker, starts a transaction, runs `SELECT 1 FROM research_projects WHERE Id = @id AND IsDeleted = FALSE FOR UPDATE`, runs the handler, and commits. The lock is on the parent project row, so it serializes dataset writes with membership changes, project submission, project delete and other dataset writes of the same project. Datasets of different projects do not block each other.

| Concurrent operation pair | Result under the project lock |
|---|---|
| Two create-version requests | One commits the next number and Draft; the second sees a Draft and returns 409. Numbers stay unique and sequential. |
| Two publish requests for the same Draft | One commits `Published`; the second reloads, sees `Published` and returns 409. |
| Two updates to the same document | Both run serially under the project lock. Each successful update increments `ContentRevision` once; the later commit becomes the stored document. Validation after either change must be rerun. |
| Publish and a document add/update/remove, asset upload/remove or metadata edit | If the edit commits first, publish sees a newer revision and stale validation and returns 409. If publish commits first, the edit sees a Published version and returns 409. |
| Validate and content edit | If validation commits first at revision R, the edit increments to R+1 and the run becomes stale for publish. If the edit commits first, validation checks the new revision R+1. The run never claims a revision it did not read. |
| Archive/deprecate and content edit or validation | One state change wins; the other returns 409. Archive discards a Draft and retains its rows and files. |
| Membership removal and dataset write | If removal commits first, the write re-checks membership and returns 403. If the write commits first, removal happens afterward. No write races a removed member. |
| Project submit-for-review and dataset write | If submit commits first, the write sees `UnderReview` and returns 409. If the write commits first, that change is committed before the project locks for review. |
| Project delete and dataset write | If project delete commits first, the dataset write sees no live project and returns 404. If the write commits first, project delete then hides it. |
| Upload file save and a concurrent state change | File save happens outside the lock. The metadata step re-checks role/state inside the lock. If the re-check fails, the saved file is deleted by compensation and the request returns 403/409. |

Additional concurrency rules:

- Validation and publish hold the project lock while they read version content and state. Phase 4 validation reads local storage metadata (file existence/size), not network storage; this keeps the lock hold bounded. A future remote provider needs a latency review (Section 16).
- Unique constraints are the final guard for version number, one Draft per dataset, external ID per version and storage key. A constraint violation maps to 409 and rolls back.
- Reads do not take the project lock and use the normal PostgreSQL read-committed snapshot. A reader may see a change committed between two separate page requests; this is standard and acceptable. A publish transaction is atomic to readers: they see either the Draft state or the Published state, never half.
- Asset file save and delete are outside database transactions. Section 9.5 defines compensation and orphan cleanup.

### 6.5 Provenance on a new version

Version metadata and provenance (`description`, `source`, `license`, `sourceUrl`, `citation`) live on the version because they can differ between releases. When a new Draft version is created, omitted fields are copied from the latest Published version if one exists; supplied fields override. If no Published version exists, omitted fields stay empty. Documents and assets are never copied. The new Draft starts with no documents, no assets and `ContentRevision = 1`. Dataset metadata (`name`, `description`, `languageCode`) stays on the dataset and does not change when versions are created.

## 7. Dataset and corpus boundaries (revised)

| Entity | What it represents | Where content lives | Phase 4 rule |
|---|---|---|---|
| `Dataset` | The research collection inside one project | PostgreSQL metadata | Owns collection identity and lifecycle. Does not hold text or file bytes directly. |
| `DatasetVersion` | One immutable Published snapshot or one editable Draft of the collection | PostgreSQL metadata and provenance | Owns `VersionNumber`, `ContentRevision` and the documents/assets of that release. |
| `DatasetDocument` | One individual text record in a version | PostgreSQL `text` column | Added through the JSON document batch endpoint. Replaced through `PUT .../documents/{documentId}` only in a Draft version. Removed only from a Draft version. |
| `DatasetAsset` | One original uploaded source file in a version, such as a CSV, JSONL or TXT file | File bytes in `IFileStorage`; metadata in PostgreSQL | Uploaded only to a Draft version. Never parsed into documents in Phase 4. |

The corpus of a version is its documents plus its attached source assets. There is no separate `Corpus` table, no folder tree and no document-to-asset mapping table.

Boundary rules:

- An asset upload, download, removal, archive or validation never creates, changes or removes a `DatasetDocument`. CSV, JSONL, TSV, TXT, JSON, Markdown and ZIP files uploaded as assets stay as opaque source files. They are source assets only in Phase 4.
- Documents enter only through the JSON batch endpoint `POST .../versions/{versionNumber}/documents`, which accepts 1..500 records with optional `ExternalId`, optional `Title` and required `Text`. In a Draft version, `PUT .../documents/{documentId}` replaces the document's `ExternalId`, `Title` and `Text`, recalculates count and hash, and increments `ContentRevision` once. Documents and assets within one version are independent sets. A version may have documents without assets, assets without documents, or both; publish still requires at least one document.
- File security inspection in Section 9 checks encoding, control characters and file signature for safety. It is not parsing or importing. It does not parse CSV/TSV rows or columns, does not parse JSON/JSONL fields, does not extract archives and does not infer documents from file content.
- Automatic parsing/import is a future feature. It would need its own endpoint, explicit provenance link, validation codes and activity types; it must not silently modify a Draft when an asset is uploaded.
- Each document can carry an optional `ExternalId` from a source corpus, an optional title and required text. `ExternalId` is unique inside a version when present. No automatic link is stored between a document and an asset in Phase 4; future import can add its own provenance.
- One `DatasetVersion` is one corpus snapshot. Its documents are ordered deterministically by `CreatedAtUtc ASC, Id ASC` and listed with pagination and stable order.
- Text is stored exactly as supplied in PostgreSQL, including Persian characters and ZWNJ, without normalization. `CharacterCount` and `TextHash` support integrity checks and duplicate detection.
- Document listing returns summaries (no full text) and supports `page`, `pageSize` and `search` over `ExternalId` and `Title`. `GET .../documents/{documentId}` returns full text. Full-text search and NLP indexing are out of scope.
- A new version starts with no documents and no assets. Uploading or adding documents to a Draft version never changes any Published version, and publishing never changes older versions.

## 8. Data validation and integrity strategy

Validation has two levels.

1. **Always-on domain invariants.** Empty text, length limits, invalid URL, unknown enum, wrong state, duplicate version number, duplicate external id and immutable published content are rejected at write time with 400 or 409. These checks cannot be bypassed by validation status.
2. **Version validation run.** `POST .../versions/{versionNumber}/validate` runs synchronous checks on a Draft version, stores an immutable `DatasetValidationRun` with issues, writes `ValidationPassed` or `ValidationFailed` activity and returns the report. It never changes corpus content. Only the latest run, when it is `Passed` with zero errors at the exact current `ContentRevision`, allows publish (Section 6.3). Validation does not parse or import assets.

### 8.1 Validation codes

| Code | Severity | Rule |
|---|---|---|
| `documents.empty` | Error | Draft version has zero documents |
| `document.integrity_mismatch` | Error | Stored `CharacterCount` or `TextHash` does not match the text (database tamper or corruption check) |
| `document.control_character` | Error | Text contains NUL or disallowed control characters (newline, carriage return and tab are allowed) |
| `document.too_long` | Error | Stored text exceeds `TextMaxLength` (defense for existing data) |
| `document.duplicate_text` | Warning | Another document in the same version has the same `TextHash`; report one warning per duplicate document |
| `metadata.source_missing` | Error | Version `Source` is empty or whitespace |
| `metadata.license_missing` | Error | Version `License` is empty or whitespace |
| `metadata.source_url_invalid` | Error | `SourceUrl` is present but not absolute `http`/`https` |
| `metadata.language_missing` | Error | Dataset `LanguageCode` is empty (defense check) |
| `metadata.citation_missing` | Warning | Citation is empty; useful for provenance but not mandatory |
| `asset.storage_missing` | Error | Storage says the asset object does not exist |
| `asset.size_mismatch` | Error | Storage size differs from stored `SizeBytes` |
| `asset.hash_mismatch` | Error | Only when a storage provider returns a content hash and it differs from `Sha256Hash` |

Validation does not detect language, classify text, tokenize, normalize Persian characters or call the AI service. It preserves the data exactly and reports checks only. Hashing and integrity checks use UTF-8 bytes and lowercase SHA-256 hex. Upload hashing is streaming, so files are not loaded into memory as a whole.

For asset storage checks the validation service calls `IFileStorage.GetInfoAsync` for each asset in the version. It checks that the object exists and that its stored size matches `SizeBytes`; `asset.hash_mismatch` is reported only if the provider returns a content hash. The local provider in Phase 4 does not re-read and re-hash the whole file during validation. Upload already computes the hash while streaming and enforces content rules. Full re-download/re-hash and deep verification of assets are a future option (Section 16). Validation does not inspect CSV rows, JSON fields or archive contents; those files stay opaque assets.

### 8.2 Publish gate

Publishing checks, inside one project-locked transaction:

1. Caller is Owner or Admin; project status is `Draft`, `Active` or `ChangesRequested`; dataset is live and `Draft` or `Active`; version is `Draft`.
2. A latest validation run exists for this version. Latest means the run with the highest `RunNumber` among all runs of the version. That latest run must be `Passed`, have zero errors, and have `ContentRevision` equal to `version.ContentRevision`.
3. A newer Failed run blocks publish even if an older Passed run exists at the same revision.
4. The version has at least one document.
5. Version becomes `Published` with `PublishedAtUtc` and `PublishedByUserId`; if the dataset was `Draft`, it becomes `Active`. `ContentRevision` does not change on publish, so the Published version keeps the exact revision that was validated.
6. Activity entries are appended (`VersionPublished`, and `DatasetStatusChanged` when dataset status changed) in the same transaction.

If any check fails, the transaction rolls back and the API returns 409 with a clear conflict message. Validation reports are not deleted; history remains. Because validation and publish share the same project lock, a content change cannot slip between the revision check and the commit; any committed change increments the revision and makes older runs stale.

## 9. File storage abstraction and provider integration

### 9.1 Interface

Add `IFileStorage` in `Application/Common/Abstractions` with a small streaming contract:

```csharp
public interface IFileStorage
{
    string ProviderName { get; }

    Task<StoredFile> SaveAsync(
        Stream content,
        FileStorageWriteOptions options,
        CancellationToken cancellationToken = default);

    Task<FileStorageInfo?> GetInfoAsync(
        string storageKey,
        CancellationToken cancellationToken = default);

    Task<FileStorageContent?> OpenReadAsync(
        string storageKey,
        CancellationToken cancellationToken = default);

    Task DeleteAsync(string storageKey, CancellationToken cancellationToken = default);
}
```

`FileStorageWriteOptions` contains `Extension`, `ContentType` and `MaxBytes`. `StoredFile` returns `StorageKey`, `ProviderName`, `SizeBytes`, `Sha256Hash`. `FileStorageInfo` returns `SizeBytes`, `ContentType` and optional `Sha256Hash`. `OpenReadAsync` returns a readable stream plus content type and size. `DeleteAsync` is idempotent (missing object is not an error).

### 9.2 Upload restrictions and content validation

Each upload request has exactly one file part and one `AssetType`. Zero files, multiple file parts, an empty file or an unknown `AssetType` return 400. The default maximum file size is 50 MiB = 52,428,800 bytes, configured by `Storage:MaxFileSizeBytes` (must be greater than 0). The limit applies to actual streamed bytes, not only to the declared `IFormFile.Length`. The upload endpoint and form options are configured to allow the file plus bounded multipart overhead (64 KiB), so an oversized file normally reaches the handler and gets the standard JSON 400 response with detail key `File`; a request rejected earlier by the server body limit gets 413.

| `AssetType` | Allowed extensions | Additional content check | Canonical stored content type |
|---|---|---|---|
| `CorpusFile` | `.csv`, `.tsv`, `.json`, `.jsonl`, `.txt` | UTF-8 text rules; `.json` and `.jsonl` must start with `{` or `[` after optional BOM and whitespace | `.csv` = `text/csv; charset=utf-8`, `.tsv` = `text/tab-separated-values; charset=utf-8`, `.json` = `application/json`, `.jsonl` = `application/x-ndjson`, `.txt` = `text/plain; charset=utf-8` |
| `MetadataFile` | `.json`, `.csv`, `.tsv`, `.txt` | Same text checks as `CorpusFile` | Same mapping as above |
| `Documentation` | `.md`, `.txt` | UTF-8 text rules | `.md` = `text/markdown; charset=utf-8`, `.txt` = `text/plain; charset=utf-8` |
| `Archive` | `.zip` | ZIP magic header `50 4B 03 04` or empty-archive header `50 4B 05 06`; no extraction | `application/zip` |
| `Other` | `.txt`, `.md` | UTF-8 text rules | Same text mapping |

Upload validation rules:

- Extension matching is case-insensitive; the stored extension is lower-case. Only the final extension is used, so `file.csv.exe` is rejected. Files with no extension are rejected. `.pdf`, `.html`, `.htm`, `.svg`, `.js`, `.exe`, `.dll`, `.sh` and all other unlisted extensions are rejected.
- `Storage:AllowedExtensions` defaults to `.csv,.tsv,.json,.jsonl,.txt,.md,.zip`. It can only narrow this set. The per-type table above is always enforced; configuration cannot add an extension to an asset type or bypass the table. Invalid configuration (unknown or unsafe extension, zero limit) fails startup.
- **Text formats** (CSV, TSV, JSON, JSONL, TXT, MD): the full stream must be valid strict UTF-8. An optional leading UTF-8 BOM is allowed. Invalid UTF-8, NUL and C0 control characters other than tab (`0x09`), LF (`0x0A`) and CR (`0x0D`) are rejected. Validation uses a bounded streaming decoder, not a full in-memory string, and never changes or normalizes bytes. CSV/TSV rows, delimiters and columns are not parsed. JSON/JSONL only get the first non-whitespace `{` or `[` check; full JSON syntax, schema and field extraction are not done.
- **ZIP**: only the magic header is checked. Archives are opaque source assets. They are not decompressed, extracted, recursively inspected or executed. A text file renamed to `.zip` fails the header check; random binary data renamed to `.txt` fails strict UTF-8.
- The client-supplied multipart content type is ignored. Stored `ContentType` and the download response use the canonical mapping above.
- `FileName` is display metadata only. It is reduced to a safe base name (both `/` and `\` path separators and control characters removed; no path segments), limited to 255 characters, and preserves non-ASCII display names. It never becomes a path. The extension used for checks comes from the sanitized name, not from a trusted client claim.
- Content inspection runs before storage save. A failed check creates no stored object, no asset row and no revision change.

### 9.3 Storage keys, path safety and configuration

- `LocalFileStorage` in `Infrastructure/Storage` implements `IFileStorage`. Configuration: `Storage:Provider` (`local` in Phase 4), `Storage:LocalRoot` (default `App_Data/storage`), `Storage:MaxFileSizeBytes` (default 52,428,800), `Storage:AllowedExtensions` (default union above), `Storage:OrphanGraceHours` (default 24). No secrets live in appsettings; deployment overrides the root with an environment variable or user secret.
- The resolved storage root must be outside `wwwroot` and must not be served by static files or any HTTP route. Startup validation resolves the full root path and rejects a root inside the web root. The root is added to `.gitignore` during implementation. Filesystem permissions restrict the root to the application service account. Tests use a temporary directory outside the repository and clean it up.
- Storage keys are generated only by the provider: `assets/{yyyy}/{MM}/{guid:N}{ext}`. `yyyy` and `MM` are UTC from `IDateTimeProvider`; `guid` is a random 128-bit identifier (`Guid.NewGuid()`, 122 random bits) with the `N` format; `ext` is the validated lower-case extension. There is no user text, user file name, project id or dataset id in the key. The key is at most 500 characters and never returned by API, errors or logs.
- Before any read, delete or path build, `LocalFileStorage` validates a key: non-empty, at most 500 characters, matches `^assets/[0-9]{4}/[0-9]{2}/[0-9a-f]{32}\.[a-z0-9]{1,10}$`, not rooted, no `..`, no backslash, no NUL. It then combines the root with the key, resolves the full path and verifies that the result starts with the root path plus a directory separator (OS-appropriate comparison). Any mismatch is rejected as an invalid key, not as a missing file.
- The provider writes to a temporary file under the root at `.tmp/{guid}.tmp`, streams bytes while computing SHA-256 and size, enforces `MaxBytes`, flushes, and moves the file to the final key with no overwrite. A failed stream or size overflow deletes the temporary file. Existing target files are never overwritten. Directory targets, symlinks and reparse points are rejected; reads open only regular files. The key format is fixed and checked again at open time.
- Storage root layout and keys are implementation details. Public DTO exposes only metadata (`storageProvider`, not `storageKey`). Only the provider resolves a key to a local path. User file names and client values never reach path APIs.

### 9.4 Authorized download

Download `GET .../versions/{versionNumber}/assets/{assetId:guid}/download`:

1. The handler authenticates and checks `includeDeleted`. Only an Admin may pass `includeDeleted=true`; any other caller gets 403.
2. The handler loads the live project, dataset, version and asset by route ids, with parent ids checked for equality. A mismatched asset id, version or dataset returns 404. For Admin audit with `includeDeleted=true`, the dataset and project are loaded with `IgnoreQueryFilters()`.
3. `DatasetAccessRules` checks role and version visibility. Viewer can download Published assets only. Owner, Collaborator, project Reviewer member and Admin can download Draft, Discarded and Published assets while live, read-only. Global non-members get 403. Soft-deleted datasets are hidden from normal routes (404); Admin audit with `includeDeleted=true` can download retained files.
4. Only after authorization does the handler call `IFileStorage.OpenReadAsync(asset.StorageKey)`. The client never sends a key or path. If the storage object is missing, the handler returns 404 and logs an internal warning with ids, never a path or key. No storage detail is returned to the caller.
5. The response streams the exact stored bytes with the stored canonical content type, `Content-Disposition: attachment` with a safe ASCII fallback and RFC 5987 `filename*` for non-ASCII display names, `X-Content-Type-Options: nosniff` and `Cache-Control: private, no-store`. No content is served inline. HTML, SVG and scripts are not accepted upload types, and files are never opened in a browser view. There is no static-file route, no public URL and no signed URL in Phase 4.
6. The handler checks that the object exists before writing response bytes, so the 404 path does not start a 200 stream. No response header includes a storage key or local path.

### 9.5 Upload, removal, compensation and orphan cleanup

Upload `POST .../versions/{versionNumber}/assets` (`multipart/form-data`, exactly one file part):

1. The handler authenticates. It may pre-check the live project, dataset, version and role with a normal read so unauthorized callers are rejected before a large file is buffered. The final check happens inside the lock.
2. Outside the DB lock and transaction, the handler validates the multipart part count, `AssetType`, sanitized file name, extension against the per-type table and configuration, and the size limit. It then inspects the stream for UTF-8, control characters and file signature as defined in Section 9.2 while counting actual bytes. Handler failure returns 400 and creates no object, row or revision; a request rejected earlier by the server body limit returns 413.
3. Outside the DB lock and transaction, the handler saves the inspected stream through `IFileStorage.SaveAsync`. The provider generates the key, writes a temp file, computes size and SHA-256 while streaming, enforces `MaxBytes`, and moves the file to the final key without overwrite. A save failure creates no row; the provider removes its temp file.
4. The handler opens `ExecuteWithProjectLockAsync(projectId, ...)` and reloads the project, dataset and version. It re-checks role with `DatasetAccessRules`, project writability, dataset status `Draft` or `Active`, and version status `Draft`. It inserts the `DatasetAsset` row with provider, internal key, canonical content type, size and hash, increments `ContentRevision` by 1, adds `AssetUploaded` activity and commits.
5. If the step 4 re-check, insert or commit fails, the handler immediately calls `IFileStorage.DeleteAsync(savedKey)` once as best-effort compensation, logs the failure with correlation id and entity ids (not the key), and rethrows the original 403, 409 or server error. No DB transaction is open during steps 2 or 3.
6. A process crash or a failed compensation after file save and before the DB commit leaves an orphan file. The object is not linked to any row; the orphan cleanup below removes it after the grace period.

Remove asset `DELETE .../versions/{versionNumber}/assets/{assetId}`:

1. Inside `ExecuteWithProjectLockAsync`, the handler re-checks the role, writable project, dataset `Draft` or `Active`, version `Draft`, and asset ownership of the version. Published, Discarded, Deprecated and Archived states return 409.
2. It hard-deletes the asset metadata row, increments `ContentRevision` by 1, adds `AssetRemoved` activity and commits.
3. Only after commit does it call `IFileStorage.DeleteAsync(storageKey)` best-effort. A commit failure keeps the row and file, and no storage delete runs. If the post-commit delete fails or the process crashes, the row is gone and the file is an orphan for the cleanup below. The API returns 204 after a successful commit and logs a failed best-effort delete.

Compensation and orphan cleanup:

- **Definition:** an orphan is a stored file under the root with no `dataset_assets` row for its provider and key, plus abandoned files in the `.tmp` directory. Files referenced by rows of `Discarded` versions, `Archived` datasets or soft-deleted datasets are **not** orphans. The reference check queries all asset rows, including filtered-out datasets with `IgnoreQueryFilters()`.
- **Immediate compensation:** upload failure calls `DeleteAsync` once. Delete is idempotent. The handler does not hold a DB lock during cleanup, and a failed delete is logged for the scanner.
- **`LocalFileStorage` scanner:** Phase 4 includes a local maintenance operation `CleanupOrphansAsync`. It lists objects under the root and `.tmp`, ignores anything last modified more recently than `Storage:OrphanGraceHours` (default 24 hours), loads referenced provider/key pairs from PostgreSQL in bounded batches (including soft-deleted datasets), and deletes only unreferenced objects. Before deleting, it re-checks that the key is still unreferenced. Files in soft-deleted datasets stay because their asset rows still reference them. It never deletes database rows. Failures leave the file for the next pass and are logged by count.
- **Invocation:** no public HTTP endpoint and no background timer are added in Phase 4. A maintenance command switch on the API host, in the same style as the existing `--promote-admin` switch, runs one cleanup pass and exits. Operators can call it manually or from their existing deployment scheduler. Tests call the maintenance service directly with a temporary storage root and a controlled clock/grace period.
- **Race safety:** the grace period prevents deletion of a just-saved file whose DB commit is still in progress. A legitimate upload request cannot stay between file save and DB commit for 24 hours. Concurrent scanners can safely race because delete is idempotent and absent files are ignored.
- **Future providers:** cleanup is provider-specific. A future object-storage provider can use its inventory or lifecycle rules with the same referenced-key rule. The application contract does not depend on local directory listing.

### 9.6 Retention behavior for datasets, versions and assets

- There is no asset soft-delete flag. Removing a Draft asset hard-deletes its metadata row and increments `ContentRevision`; the file is deleted after commit or becomes an orphan if deletion fails. Old validation runs may keep the removed `AssetId` as a snapshot value, but the row has no foreign key and the asset cannot be downloaded.
- Assets and documents of a `Discarded` version are retained and stay immutable. Owner, Collaborator, project Reviewer member and Admin can read discarded version metadata, documents, assets and validation reports as history. Viewer cannot read discarded versions (403 on direct access; omitted from lists). Files stay stored for audit and are not orphans.
- Assets and documents of `Published` versions are retained indefinitely in Phase 4.
- Dataset archive retains all Published versions and the discarded Draft content. Dataset soft delete retains all versions, documents, assets, validation runs and activity rows. Normal routes return 404 for a soft-deleted dataset; Admin audit with `includeDeleted=true` can read metadata, text, reports and download retained files.
- The orphan scanner treats files referenced by soft-deleted dataset asset rows as referenced and never deletes them. Phase 4 has no restore or purge endpoint. A future purge must delete database rows and then storage objects in an explicit, audited maintenance flow; deleting files first would create broken rows on rollback.

### 9.7 Future providers

`StorageProvider` is stored on every asset. A future S3/MinIO/Azure provider implements `IFileStorage` without changing domain or API DTOs. A future multi-provider registry can resolve the provider by the stored name and keep old assets readable after a provider switch. Orphan cleanup is provider-specific and uses the same referenced-key rule. Phase 4 deliberately ships only the local provider; no cloud SDK or credential format is introduced now.

## 10. API endpoint specification

All routes live under `/api/v1`, use bearer JWT via `.RequireAuthorization()`, follow the existing direct-payload success convention, the existing `ApiResponse` error contract, and include `.WithName`, `.WithSummary`, `.WithDescription` and `.Produces` metadata for OpenAPI/Swagger. New tags: `Datasets`, `Dataset Versions`, `Dataset Documents`, `Dataset Assets`, `Dataset Validation`, `Dataset Activity`, `Dataset Audit`.

Common query rules: `page >= 1`, `pageSize` 1..100 (default 20); unknown enum values return 400 with detail key; `includeDeleted=true` is administrator-only and otherwise 403; deleted project/dataset normally returns 404. Write operations return 409 for wrong project/dataset/version state.

### 10.1 Endpoint table

| Method | Route | Authorization / state | Success |
|---|---|---|---|
| POST | `/projects/{projectId}/datasets` | Admin, Owner, Collaborator; project writable | 201 `DatasetDto` |
| GET | `/projects/{projectId}/datasets` | Admin or project member (Owner, Collaborator, project Reviewer, Viewer); `includeDeleted` Admin only; `page`, `pageSize`, `status`, `search`, `sortBy`, `sortDirection` | 200 `PagedResult<DatasetDto>` |
| GET | `/projects/{projectId}/datasets/{datasetId}` | Admin or project member; `includeDeleted` Admin only | 200 `DatasetDto` |
| PUT | `/projects/{projectId}/datasets/{datasetId}` | Admin, Owner, Collaborator; live dataset Draft/Active; project writable | 200 `DatasetDto` |
| DELETE | `/projects/{projectId}/datasets/{datasetId}` | Admin, Owner; live dataset in any status; project writable; soft delete | 204 |
| POST | `/projects/{projectId}/datasets/{datasetId}/deprecate` | Admin, Owner; live dataset Active, no Draft; project writable | 200 `DatasetDto` |
| POST | `/projects/{projectId}/datasets/{datasetId}/archive` | Admin, Owner; live dataset Draft/Active/Deprecated; project writable; discards a Draft in the same transaction | 200 `DatasetDto` |
| GET | `/projects/{projectId}/datasets/{datasetId}/versions` | Admin or project member; Viewer sees Published only, internal roles see Draft/Published/Discarded; `status`, `includeDeleted` Admin only | 200 `PagedResult<DatasetVersionDto>` |
| POST | `/projects/{projectId}/datasets/{datasetId}/versions` | Admin, Owner, Collaborator; live dataset Draft/Active, no Draft; project writable | 201 `DatasetVersionDto` |
| GET | `/projects/{projectId}/datasets/{datasetId}/versions/{versionNumber:int}` | Admin or project member; Viewer Published only (Draft/Discarded 403); `includeDeleted` Admin only | 200 `DatasetVersionDto` |
| PUT | `/projects/{projectId}/datasets/{datasetId}/versions/{versionNumber:int}` | Admin, Owner, Collaborator; version Draft; project writable | 200 `DatasetVersionDto` |
| POST | `/projects/{projectId}/datasets/{datasetId}/versions/{versionNumber:int}/discard` | Admin, Owner, Collaborator; version Draft; project writable | 200 `DatasetVersionDto` |
| POST | `/projects/{projectId}/datasets/{datasetId}/versions/{versionNumber:int}/validate` | Admin, Owner, Collaborator; version Draft; project writable | 201 `DatasetValidationRunDto` |
| GET | `/projects/{projectId}/datasets/{datasetId}/versions/{versionNumber:int}/validation-runs` | Admin or project member; Viewer Published only; `includeDeleted` Admin only | 200 `PagedResult<DatasetValidationRunSummaryDto>` |
| GET | `/projects/{projectId}/datasets/{datasetId}/versions/{versionNumber:int}/validation-runs/{runId:guid}` | Admin or project member; Viewer Published only; `includeDeleted` Admin only | 200 `DatasetValidationRunDto` |
| POST | `/projects/{projectId}/datasets/{datasetId}/versions/{versionNumber:int}/publish` | Admin, Owner; version Draft; project writable; latest validation run Passed at current revision; at least one document | 200 `DatasetVersionDto` |
| GET | `/projects/{projectId}/datasets/{datasetId}/versions/{versionNumber:int}/documents` | Admin or project member; Viewer Published only; `page`, `pageSize`, `search`, `includeDeleted` Admin only | 200 `PagedResult<DatasetDocumentSummaryDto>` |
| POST | `/projects/{projectId}/datasets/{datasetId}/versions/{versionNumber:int}/documents` | Admin, Owner, Collaborator; version Draft; project writable; 1..500 documents; JSON only | 201 `DatasetDocumentBatchResultDto` |
| PUT | `/projects/{projectId}/datasets/{datasetId}/versions/{versionNumber:int}/documents/{documentId:guid}` | Admin, Owner, Collaborator; version Draft; project writable; replaces `externalId`, `title` and `text`; recomputes count and hash; increments `ContentRevision` once | 200 `DatasetDocumentDto` |
| GET | `/projects/{projectId}/datasets/{datasetId}/versions/{versionNumber:int}/documents/{documentId:guid}` | Admin or project member; Viewer Published only; `includeDeleted` Admin only | 200 `DatasetDocumentDto` |
| DELETE | `/projects/{projectId}/datasets/{datasetId}/versions/{versionNumber:int}/documents/{documentId:guid}` | Admin, Owner, Collaborator; version Draft; project writable | 204 |
| GET | `/projects/{projectId}/datasets/{datasetId}/versions/{versionNumber:int}/assets` | Admin or project member; Viewer Published only; `page`, `pageSize`, `includeDeleted` Admin only | 200 `PagedResult<DatasetAssetDto>` |
| POST | `/projects/{projectId}/datasets/{datasetId}/versions/{versionNumber:int}/assets` | Admin, Owner, Collaborator; version Draft; project writable; exactly one file part; rules in Section 9.2; metadata plus stored file only | 201 `DatasetAssetDto` |
| GET | `/projects/{projectId}/datasets/{datasetId}/versions/{versionNumber:int}/assets/{assetId:guid}/download` | Admin or project member; Viewer Published only; parent IDs must match; `includeDeleted` Admin only; asset must exist | 200 stream |
| DELETE | `/projects/{projectId}/datasets/{datasetId}/versions/{versionNumber:int}/assets/{assetId:guid}` | Admin, Owner, Collaborator; version Draft; project writable | 204 |
| GET | `/projects/{projectId}/datasets/{datasetId}/activity` | Admin or project member; `page`, `pageSize`, `includeDeleted` Admin only | 200 `PagedResult<DatasetActivityDto>` |
| GET | `/datasets/deleted` | `Administrator` only | 200 `PagedResult<DeletedDatasetDto>` |

Query and audit notes:

- An asset upload creates only `DatasetAsset` metadata and a stored source file. It never parses the file into `DatasetDocument` rows. Documents are added only by the JSON batch endpoint.
- `includeDeleted=true` is accepted on dataset, version, validation, document (list and full text) and asset (list and download) reads, and on dataset activity. It is Admin-only; a non-admin value of `true` returns 403 even when the resource is live. The Admin audit path loads project and dataset with `IgnoreQueryFilters()`, so Admin can read metadata, full text and retained raw files of a soft-deleted dataset or a dataset hidden by a soft-deleted project.
- A soft-deleted project or dataset without `includeDeleted` returns 404 for all normal read and write routes. No write route accepts `includeDeleted`.
- `GET /datasets/deleted` lists only datasets with `IsDeleted = true`. Datasets hidden only because their project is soft-deleted are not in this list; use nested audit reads with `includeDeleted=true`.
- Route `/datasets/deleted` has no GUID conflict with nested dataset routes.

### 10.2 DTO shapes

- `DatasetDto`: `id`, `projectId`, `name`, `description`, `languageCode`, `status`, `latestVersionNumber`, `draftVersionNumber` (nullable), `latestPublishedVersionNumber` (nullable), `createdAtUtc`, `updatedAtUtc`.
- `DatasetVersionDto`: `id`, `datasetId`, `versionNumber`, `status`, `description`, `source`, `license`, `sourceUrl`, `citation`, `contentRevision`, `documentCount`, `assetCount`, `totalCharacterCount`, `publishedAtUtc`, `publishedByUserId`, `discardedAtUtc`, `createdAtUtc`, `updatedAtUtc`.
- `DatasetDocumentSummaryDto`: `id`, `datasetVersionId`, `externalId`, `title`, `characterCount`, `textHash`, `createdAtUtc`.
- `DatasetDocumentDto`: summary fields plus `text`.
- `DatasetAssetDto`: `id`, `datasetVersionId`, `assetType`, `fileName`, `contentType`, `sizeBytes`, `sha256Hash`, `storageProvider`, `createdAtUtc`. `storageKey` is never returned.
- `DatasetValidationRunSummaryDto`: `id`, `datasetVersionId`, `runNumber`, `status`, `contentRevision`, `errorCount`, `warningCount`, `isTruncated`, `runAtUtc`, `runByUserId`.
- `DatasetValidationRunDto`: summary plus `documentCount`, `assetCount`, `totalCharacterCount`, `issues`: `[{severity, code, message, documentId, assetId}]`.
- `DatasetDocumentBatchResultDto`: `{ addedCount, documentIds }`.
- `DatasetActivityDto`: `id`, `datasetId`, `actorUserId`, `type`, `summary`, `createdAtUtc`.
- `DeletedDatasetDto`: `id`, `projectId`, `name`, `status`, `latestVersionNumber`, `createdAtUtc`, `deletedAtUtc`, `deletedByUserId`.

Counts on version DTOs are projection queries over documents/assets; there are no stale denormalized counters. Validation runs store their own frozen snapshot counts.

### 10.3 Request and response examples

Create dataset - `POST /api/v1/projects/{projectId}/datasets` (Owner, Collaborator or Admin; project Draft/Active/ChangesRequested):

```json
{
  "name": "Persian Toxicity Tweets v1",
  "description": "Curated Persian tweets for toxicity research",
  "languageCode": "fa"
}
```

201 response:

```json
{
  "id": "019b1a2c-1111-7000-8000-000000000001",
  "projectId": "019b1a2c-0000-7000-8000-000000000001",
  "name": "Persian Toxicity Tweets v1",
  "description": "Curated Persian tweets for toxicity research",
  "languageCode": "fa",
  "status": "Draft",
  "latestVersionNumber": 1,
  "draftVersionNumber": 1,
  "latestPublishedVersionNumber": null,
  "createdAtUtc": "2026-12-23T18:00:00Z",
  "updatedAtUtc": "2026-12-23T18:00:00Z"
}
```

Update draft version metadata - `PUT .../versions/1` (Owner, Collaborator or Admin; version Draft):

```json
{
  "description": "First curated release",
  "source": "Public posts collected for academic research",
  "license": "CC-BY-4.0",
  "sourceUrl": "https://example.org/source",
  "citation": "Example Research Group (2026), Persian Toxicity Tweets"
}
```

Add documents batch - `POST .../versions/1/documents` (Owner, Collaborator or Admin; version Draft; 1..500 docs):

```json
{
  "documents": [
    { "externalId": "tweet-0001", "title": "Sample one", "text": "این یک متن فارسی نمونه است." },
    { "externalId": "tweet-0002", "text": "نمونه دوم برای بررسی داده‌ها." }
  ]
}
```

201 response:

```json
{
  "addedCount": 2,
  "documentIds": [
    "019b1a2c-2222-7000-8000-000000000001",
    "019b1a2c-2222-7000-8000-000000000002"
  ]
}
```

Update draft document - `PUT .../versions/1/documents/{documentId}` (Owner, Collaborator or Admin; version Draft only):

```json
{
  "externalId": "tweet-0001",
  "title": "Sample one (corrected)",
  "text": "این یک متن فارسی اصلاح‌شده است."
}
```

200 response (shape; `characterCount` and `textHash` are recalculated from the new text):

```json
{
  "id": "019b1a2c-2222-7000-8000-000000000001",
  "datasetVersionId": "019b1a2c-4444-7000-8000-000000000001",
  "externalId": "tweet-0001",
  "title": "Sample one (corrected)",
  "characterCount": 34,
  "textHash": "b94d27b9934d3e08a52e52d7da7dabfac484efe37a5380ee9088f7ace2efcde9",
  "text": "این یک متن فارسی اصلاح‌شده است.",
  "createdAtUtc": "2026-12-23T18:02:00Z"
}
```

A successful PUT increments `ContentRevision` exactly once, even when the submitted values match the stored values. A `Published` or `Discarded` version returns 409. The request replaces all three editable fields; omitted optional fields are stored as null. The response never includes a storage key or internal path.

Run validation - `POST .../versions/1/validate` (Owner, Collaborator or Admin; version Draft):

```json
{
  "id": "019b1a2c-3333-7000-8000-000000000001",
  "datasetVersionId": "019b1a2c-4444-7000-8000-000000000001",
  "runNumber": 1,
  "status": "Passed",
  "contentRevision": 3,
  "documentCount": 2,
  "assetCount": 0,
  "totalCharacterCount": 63,
  "errorCount": 0,
  "warningCount": 1,
  "isTruncated": false,
  "runAtUtc": "2026-12-23T18:05:00Z",
  "runByUserId": "019b1a2c-5555-7000-8000-000000000001",
  "issues": [
    {
      "severity": "Warning",
      "code": "metadata.citation_missing",
      "message": "Citation is empty.",
      "documentId": null,
      "assetId": null
    }
  ]
}
```

This passing run has one non-blocking citation warning. Any error issue makes the run `Failed` and blocks publish until the issue is fixed and a new run passes at the new revision. Example revision sequence: create dataset = 1, update version metadata = 2, add document batch = 3, validation records 3, publish keeps 3 (publish does not increment).

Publish - `POST .../versions/1/publish` (Owner or Admin; version Draft; latest run Passed at current revision):

```json
{
  "id": "019b1a2c-4444-7000-8000-000000000001",
  "datasetId": "019b1a2c-1111-7000-8000-000000000001",
  "versionNumber": 1,
  "status": "Published",
  "description": "First curated release",
  "source": "Public posts collected for academic research",
  "license": "CC-BY-4.0",
  "sourceUrl": "https://example.org/source",
  "citation": "Example Research Group (2026), Persian Toxicity Tweets",
  "contentRevision": 3,
  "documentCount": 2,
  "assetCount": 0,
  "totalCharacterCount": 63,
  "publishedAtUtc": "2026-12-23T18:06:00Z",
  "publishedByUserId": "019b1a2c-5555-7000-8000-000000000001",
  "discardedAtUtc": null,
  "createdAtUtc": "2026-12-23T18:00:00Z",
  "updatedAtUtc": "2026-12-23T18:06:00Z"
}
```

Upload asset - `POST .../versions/1/assets` (multipart; Owner, Collaborator or Admin; version Draft):

```http
POST /api/v1/projects/{projectId}/datasets/{datasetId}/versions/1/assets HTTP/1.1
Authorization: Bearer <accessToken>
Content-Type: multipart/form-data; boundary=----boundary

------boundary
Content-Disposition: form-data; name="assetType"

CorpusFile
------boundary
Content-Disposition: form-data; name="file"; filename="corpus.csv"
Content-Type: text/csv

<file bytes>
------boundary--
```

201 response:

```json
{
  "id": "019b1a2c-6666-7000-8000-000000000001",
  "datasetVersionId": "019b1a2c-4444-7000-8000-000000000001",
  "assetType": "CorpusFile",
  "fileName": "corpus.csv",
  "contentType": "text/csv; charset=utf-8",
  "sizeBytes": 2048,
  "sha256Hash": "9f86d081884c7d659a2feaa0c55ad015a3bf4f1b2b0b822cd15d6c15b0f00a08",
  "storageProvider": "local",
  "createdAtUtc": "2026-12-23T18:04:00Z"
}
```

The upload example shows one file part. The handler rejects zero or multiple file parts, forbidden extensions, empty files, invalid UTF-8, disallowed control characters and a bad file signature before storage. The client `Content-Type: text/csv` is ignored; the stored canonical type is `text/csv; charset=utf-8`. Upload creates only asset metadata and a stored source file; it does not parse CSV rows into documents.

Download asset returns `200` with the stored canonical `Content-Type`, `Content-Disposition: attachment` (with an RFC 5987 name for non-ASCII display names), `X-Content-Type-Options: nosniff` and `Cache-Control: private, no-store`. A missing stored object returns 404 without a local path or key. Error responses use the existing `ApiResponse` shape; for example a publish before validation returns `409` with `error.code = "conflict"`, and a bad document body returns `400` with `error.details.Text`. Storage keys never appear in success or error JSON.

### 10.4 Error status summary

| Situation | Status |
|---|---|
| Missing/invalid field, bad enum, bad document batch, bad URL, too many docs, zero/multiple upload parts, forbidden extension or asset type, empty file, invalid UTF-8, disallowed control character, bad ZIP/JSON signature | 400 |
| Missing or invalid bearer token | 401 |
| Wrong project role, non-member, global Reviewer non-member, Viewer requesting Draft/Discarded content, non-admin `includeDeleted` | 403 |
| Project, dataset, version, document, asset or run missing, mismatched parent id, or soft deleted on a normal route | 404 |
| Project UnderReview/Approved/Archived for a dataset write; stale or non-latest-passed validation; no Draft allowed; publish gate fails; write to Deprecated/Archived dataset; write to Published/Discarded version | 409 |
| Upload larger than configured limit read by the handler | 400 detail `File` |
| Request rejected by the HTTP body limit before the handler | 413 |

## 11. Database schema and indexes

All tables are PostgreSQL, generated by EF Core Fluent API in `Persistence/Configurations`, enums stored as strings, `DateTimeOffset` as `timestamptz`, and Guid version 7 primary keys from the domain base classes. Table and column names follow Phase 3: snake_case table names, quoted PascalCase columns.

### 11.1 Tables

`datasets`

| Column | Type | Notes |
|---|---|---|
| `Id` | `uuid` | PK |
| `ProjectId` | `uuid` | FK `research_projects`, cascade for future hard purge |
| `Name` | `varchar(200)` | required |
| `Description` | `varchar(2000)` | nullable |
| `LanguageCode` | `varchar(16)` | required, default `fa` |
| `Status` | `varchar(20)` | `Draft`, `Active`, `Deprecated`, `Archived` |
| `LatestVersionNumber` | `integer` | default 0 |
| `IsDeleted`, `DeletedAtUtc`, `DeletedByUserId` | `bool`, `timestamptz`, `uuid` | soft delete; user FK `SET NULL` |
| Audit columns | `timestamptz`, `varchar(100)` | `CreatedAtUtc`, `CreatedBy`, `UpdatedAtUtc`, `UpdatedBy` |

`dataset_versions`

| Column | Type | Notes |
|---|---|---|
| `Id` | `uuid` | PK |
| `DatasetId` | `uuid` | FK `datasets`, cascade |
| `VersionNumber` | `integer` | >= 1 |
| `Status` | `varchar(20)` | `Draft`, `Published`, `Discarded` |
| `Description`, `Source` | `varchar(2000)` | nullable |
| `License` | `varchar(100)` | nullable |
| `SourceUrl` | `varchar(500)` | nullable |
| `Citation` | `varchar(1000)` | nullable |
| `ContentRevision` | `integer` | default 1 |
| `PublishedAtUtc`, `PublishedByUserId` | `timestamptz`, `uuid` | user FK `SET NULL` |
| `DiscardedAtUtc` | `timestamptz` | nullable |
| Audit columns | as above | |

`dataset_documents`

| Column | Type | Notes |
|---|---|---|
| `Id` | `uuid` | PK |
| `DatasetVersionId` | `uuid` | FK `dataset_versions`, cascade |
| `ExternalId` | `varchar(100)` | nullable |
| `Title` | `varchar(300)` | nullable |
| `Text` | `text` | required, raw Unicode text |
| `CharacterCount` | `integer` | required |
| `TextHash` | `varchar(64)` | required, lowercase hex |
| Audit columns | as above | |

`dataset_assets`

| Column | Type | Notes |
|---|---|---|
| `Id` | `uuid` | PK |
| `DatasetVersionId` | `uuid` | FK `dataset_versions`, cascade |
| `AssetType` | `varchar(30)` | enum string |
| `FileName` | `varchar(255)` | display name only |
| `ContentType` | `varchar(100)` | canonical content type from validated extension/signature; client type is ignored |
| `SizeBytes` | `bigint` | > 0 |
| `Sha256Hash` | `varchar(64)` | required |
| `StorageProvider`, `StorageKey` | `varchar(32)`, `varchar(500)` | required; key internal only, generated in fixed `assets/{yyyy}/{MM}/{guid:N}{ext}` form; never returned or exposed in logs |
| Audit columns | as above | |

`dataset_validation_runs`: `Id`, `DatasetVersionId` (FK cascade), `RunNumber` (`integer` >= 1), `Status` (`varchar(20)`), `ContentRevision`, `DocumentCount`, `AssetCount`, `TotalCharacterCount` (`bigint`), `ErrorCount`, `WarningCount`, `IsTruncated` (`bool`), `RunAtUtc`, `RunByUserId` (FK `users`, `SET NULL`).

Implementation note (Phase 4 closeout, 2026-12-24): the approved design lists `RunByUserId`
as `SET NULL` on user deletion. The implemented Domain property is a non-nullable `Guid` and
the EF configuration and migration `AddDatasets` use `ON DELETE RESTRICT` instead. A
physical delete of a user with validation runs is therefore blocked, while user
deactivation still works. This protects the validation audit record but differs from the
design. Changing to `SET NULL` needs an approved migration and nullable Domain/application
handling; Phase 4 closeout does not change Domain nullability, schema or migrations.

`dataset_validation_issues`: `Id`, `ValidationRunId` (FK cascade), `Severity` (`varchar(20)`), `Code` (`varchar(64)`), `Message` (`varchar(500)`), `DocumentId` (`uuid` nullable), `AssetId` (`uuid` nullable). No hard FK to documents/assets because a draft item can be removed later and the report must keep its snapshot identifiers.

`dataset_activities`: `Id`, `DatasetId` (FK cascade), `ActorUserId` (FK `users`, `SET NULL`), `Type` (`varchar(50)`), `Summary` (`varchar(500)`), `CreatedAtUtc`.

No `dataset_members` table: dataset access derives from project membership. No dataset column is added to existing tables in Phase 4.

Schema rules:

- `dataset_assets` has no soft-delete column. Removing a Draft asset hard-deletes its row. Assets of soft-deleted datasets keep their rows and files. Every stored object is matched to an asset row by `(StorageProvider, StorageKey)`.
- Published and Discarded immutability is enforced by domain rules and handlers, not by a database trigger. No Phase 4 migration adds triggers, functions or stored procedures.
- `dataset_validation_runs` stores the exact `ContentRevision` checked and a per-version `RunNumber`. Latest-run lookup is the maximum `RunNumber`; a unique index `(DatasetVersionId, RunNumber)` guards it.
- `ExternalId` uniqueness is checked again on batch add and on document PUT inside the project lock; the partial unique index is the final guard. Document PUT modifies the existing row only. It never moves a document to another version or changes its `DatasetVersionId`.

### 11.2 Indexes and query filters

| Index | Purpose |
|---|---|
| `IX_datasets_ProjectId_Name` unique, filter `"IsDeleted" = false` | One live dataset name per project; reused name after soft delete |
| `IX_datasets_ProjectId_Status` | List/filter datasets in a project |
| `IX_datasets_IsDeleted_DeletedAtUtc` | Administrator deleted-dataset audit |
| `IX_dataset_versions_DatasetId_VersionNumber` unique | No duplicate version numbers |
| `IX_dataset_versions_DatasetId` unique, filter `"Status" = 'Draft'` | At most one Draft version per dataset |
| `IX_dataset_versions_DatasetId_Status` | Version list and publish checks |
| `IX_dataset_documents_DatasetVersionId_ExternalId` unique, filter `"ExternalId" IS NOT NULL` | Unique source id inside a version |
| `IX_dataset_documents_DatasetVersionId_TextHash` | Duplicate text detection |
| `IX_dataset_documents_DatasetVersionId_CreatedAtUtc` | Stable document paging |
| `IX_dataset_assets_DatasetVersionId_CreatedAtUtc` | Asset listing |
| `IX_dataset_assets_StorageProvider_StorageKey` unique | No shared storage key |
| `IX_dataset_validation_runs_DatasetVersionId_RunNumber` unique | One row per run number; latest run is max `RunNumber` |
| `IX_dataset_validation_runs_DatasetVersionId_RunAtUtc` | Run history ordered by time |
| `IX_dataset_validation_issues_ValidationRunId` | Report loading |
| `IX_dataset_activities_DatasetId_CreatedAtUtc` | Activity paging |

EF Core global query filter `Dataset.IsDeleted == false` hides soft-deleted datasets from normal queries. Live datasets and their child rows are reachable by permitted project readers and Admin. For a soft-deleted dataset, child rows stay in the database and are reachable only through the administrator audit path that loads the dataset with `IgnoreQueryFilters()`. Deleted projects already have their own query filter; dataset handlers require a live project unless an administrator uses an `includeDeleted` audit route.

## 12. Migration strategy and existing-data compatibility

- Add one new EF Core migration named `AddDatasets` after `20261223171333_AddProjectCollaboration` (matching the example name in `docs/development.md`).
- The migration only creates the seven new tables and their indexes/foreign keys. It does not alter `research_projects`, `project_members`, `project_reviews`, `project_activities`, `text_analysis_records`, `evaluation_runs`, Identity tables or existing migration history.
- No backfill is required. Existing projects start with zero datasets. Existing `EvaluationRun.DatasetName` remains an unchanged legacy string; Phase 4 does not create a conflicting FK or rename it. A future phase can add an optional `DatasetVersionId` there without breaking existing rows.
- `Down` drops only the new tables in reverse dependency order; Phase 1-3 data stays intact.
- Apply the migration to `zabanlab_tests` (integration tests migrate automatically) and `zabanlab_dev`, then verify `dotnet ef migrations has-pending-model-changes` reports no pending changes.
- New storage configuration is settings only, not a migration: `Storage:Provider`, `Storage:LocalRoot`, `Storage:MaxFileSizeBytes`, `Storage:AllowedExtensions`, `Storage:OrphanGraceHours`. Existing `appsettings` files contain no secrets. Local storage root stays out of git. No trigger, function or stored procedure is added.
- API additions are additive under `/api/v1`. Existing project, membership, review, activity and soft-delete endpoints and DTOs keep their current shapes.
- Rollout order for implementation: domain and domain tests -> application contracts/handlers -> infrastructure/configurations/repositories/local storage with content inspection and orphan cleanup -> migration -> endpoints/Swagger -> PostgreSQL integration tests -> docs. Each milestone builds and runs its relevant tests before a separate commit on a new Phase 4 branch.

## 13. Unit and integration test scenarios

Keep all existing 204 tests unchanged and passing. Add Phase 4 tests in the existing xUnit projects and patterns.

### 13.1 Domain tests

- `Dataset`: valid create, empty/long name, description/language limits, invalid language tag, metadata update allowed only in Draft/Active and blocked in Deprecated/Archived. Every lifecycle transition in Section 5.1: Draft to Active only through first publish, Active stays Active on later publish, Deprecated only from Active with no Draft, Archive from Draft/Active/Deprecated, Archive discards a Draft, Archived rejects status/content/lifecycle changes. Forbidden transitions return errors: Draft to Deprecated, Deprecated to Active or Draft, Archived to any status, Active to Draft. No reopen domain method exists. Soft delete works from every non-deleted status, rejects a second delete, and deleted datasets reject all mutations. Version number allocation is monotonic and never decreases.
- `DatasetVersion`: valid create, invalid number, metadata limits and URL validation, publish/discard only from Draft, Published and Discarded reject every mutation, no unpublish/reopen. `ContentRevision` increments by exactly 1 for changed metadata, added/removed docs/assets; unchanged by identical metadata, validation, publish, discard, dataset metadata or activity. A new version starts at revision 1.
- `DatasetDocument`: required text, whitespace-only rejected, max length, exact text preservation including Persian characters and ZWNJ, SHA-256 and character count, optional ExternalId/Title limits, add/remove/update in Draft. `Update` replaces ExternalId, Title and Text, validates them and recalculates count and hash without normalizing text. It never changes DatasetVersionId. No domain operation creates a document from an asset.
- `DatasetAsset`: required fields, hash format, size bounds, canonical content type, display filename sanitization, key pattern and no asset soft-delete flag. Published/Discarded mutation rejected; soft-deleted dataset retains asset rows.
- `DatasetValidationRun` and issues: status derived from errors, count fields, issue cap/truncation flag, revision binding, monotonic `RunNumber` and exact code strings. The latest run is the highest `RunNumber`.
- `DatasetAccessRules`: full matrix for Admin, Owner, Collaborator, project Reviewer, project Viewer and no-role/global non-member inputs. It receives no global Reviewer flag. Assert Viewer cannot read Draft/Discarded metadata, docs, assets or validation reports; project Reviewer reads them but has no writes; global non-member has no access; includeDeleted is Admin-only; all six project statuses for write guard; Admin can read soft-deleted with audit flag.

### 13.2 Application handler tests with in-memory fakes

- Create dataset: creates dataset, version 1 Draft, both activity entries and audit fields in one transaction; duplicate name; project not found. Only Admin, Owner and Collaborator succeed. Viewer, project Reviewer, global Reviewer non-member and global Researcher non-member get 403.
- List/get dataset: all five roles and Admin; non-member 403; soft-deleted 404; admin `includeDeleted=true` returns deleted; non-admin `includeDeleted=true` 403 even when live; search/sort/paging and status filter.
- Read visibility: Viewer lists omit Draft and Discarded versions and get 403 on direct Draft/Discarded version, document, asset or validation report; project Reviewer reads Draft and Discarded content read-only; global non-member 403 even for Published content. Admin audit `includeDeleted=true` can read full text and download files of a soft-deleted dataset.
- Update dataset metadata: Owner/Collaborator/Admin allowed in Draft/Active; Reviewer/Viewer forbidden; Deprecated/Archived 409; duplicate name; project UnderReview/Approved/Archived 409.
- Lifecycle: deprecate Active with no draft; deprecate with draft 409; deprecate Draft/Deprecated/Archived 409; archive from Draft/Active/Deprecated discards Draft and writes VersionDiscarded plus DatasetStatusChanged; archive Discarded/Published version rows unchanged and retained; Archived rejects version/content/lifecycle writes; soft delete from any status allowed for Owner/Admin only and blocked for the other roles.
- Versions: initial version 1; create version copies provenance from latest Published and does not copy documents or assets; no second Draft; version number increments after discard and is never reused (discard v2 then create v3); deleted/deprecated/archived dataset blocks; discard Draft; dataset metadata edit does not change version revision; validation/publish/discard do not change version revision.
- Revision rules: changed Draft metadata +1, identical update +0 with no activity; document batch +1 once; document removal +1; asset upload commit +1; asset removal commit +1; failed batch/conflict/rollback +0.
- Documents: batch 1..500, empty batch rejected, max text, ExternalId duplicate conflict, remove only in Draft, Published/Discarded removal 409, list paging/search, get full text. PUT document works only in Draft for Admin, Owner and Collaborator; Reviewer and Viewer get 403. PUT recalculates character count and SHA-256, replaces omitted optional fields with null, bumps revision exactly once including identical values, rejects duplicate ExternalId, and writes `DocumentUpdated` activity. Published/Discarded PUT returns 409. Viewer/Reviewer cannot update.
- Assets: upload creates metadata, canonical content type, revision bump and activity; no document rows created from CSV/JSONL/TXT asset upload; remove in Draft; Published/Discarded removal 409; storage save failure creates no row; DB re-check/commit failure calls DeleteAsync exactly once as compensation; delete failure after commit returns success and leaves orphan; key never appears in DTO/error/activity.
- Upload inspection: asset-type extension matrix, case-insensitive extension, double extension rejected, no extension rejected, zero-byte rejected, over-limit rejected; strict UTF-8 with optional BOM, invalid UTF-8 rejected, NUL and disallowed controls rejected, tab/LF/CR allowed, JSON/JSONL start check, ZIP magic check, renamed text ZIP rejected; bytes are stored unmodified.
- Validation: no docs error; missing source/license errors; invalid URL; duplicate text warning; citation warning; integrity mismatch; missing storage object/size mismatch; optional hash mismatch; issue cap; run history. Publish rejects no run, failed run, stale revision, zero documents; newer Failed run at same revision blocks older Passed run; rerun Passed at same revision allows publish. Publish success sets Draft dataset to Active, keeps Active for later versions, keeps validated ContentRevision unchanged, and writes correct activities.
- Soft delete and audit: Owner/Admin allowed; Collaborator/Reviewer/Viewer 403; normal reads 404; activity preserved; Admin deleted list and `includeDeleted=true` activity/version/document/asset download work; non-admin 403; dataset hidden by soft-deleted project is absent from deleted list but visible with nested admin audit; name reusable after soft delete; project delete does not set dataset soft-delete fields.
- Activity: paging order/type/summary, summaries contain no corpus text, file bytes, storage keys or secrets; Admin includeDeleted only.

### 13.3 Infrastructure and storage tests

- `LocalFileStorage`: save/read/info/delete round trip, SHA-256 and size, max bytes rejection, temp-file move, no overwrite, missing object returns null, idempotent delete. Key generator matches the fixed pattern and ignores all user names. Reject malformed keys, `..`, rooted keys, backslashes, NUL, paths outside root, directory targets, symlinks/reparse points and traversal attempts. Root inside `wwwroot` fails startup validation. Use a temporary root outside the repository and clean it up.
- Orphan cleanup: old unreferenced file is deleted; fresh unreferenced file within grace is kept; referenced files of live, Draft, Published, Discarded, Archived and soft-deleted datasets are kept; abandoned `.tmp` files older than grace are removed; delete failure keeps the file for a later pass; database rows are never deleted; referenced-key lookup includes soft-deleted rows; scanner does not touch live database content.
- EF configuration/model: unique indexes, partial Draft index, soft-delete query filter, cascade/SET NULL behavior, canonical content type and key column limits; no pending model changes; no trigger/function in migration.
- Migration smoke test: apply `AddDatasets` to `zabanlab_tests`, verify existing Phase 1-3 rows remain and seven new tables exist. Existing data compatibility check for `research_projects`, `project_members`, `project_reviews`, `project_activities`, `text_analysis_records` and `evaluation_runs`.

### 13.4 PostgreSQL endpoint and authorization tests

- End-to-end happy path: Owner creates project and dataset -> version 1 Draft revision 1 -> update provenance revision 2 -> add Persian documents revision 3 -> validation Passed at revision 3 -> publish succeeds, contentRevision stays 3 -> dataset Active. Create version 2 Draft (no copied docs), add and validate, publish; version 1 and version 2 stay unchanged and readable.
- Actor matrix over real HTTP for global Administrator, project Owner, project Collaborator, project Reviewer member, project Viewer member, non-member global Researcher, non-member global Reviewer and a user with no project role. Assert exact 200/201/204/400/403/404/409 outcomes. Explicitly assert global Reviewer non-member gets 403 on Published metadata, documents, raw downloads, validation reports and activity. Assert Viewer gets 403 on Draft/Discarded direct reads and sees only Published in lists; project Reviewer reads Draft and Discarded history but all writes return 403.
- Project lifecycle: submit project with an existing dataset Draft -> submit succeeds (Phase 3 unchanged), dataset writes return 409 and reads work; withdraw -> writes work again; ChangesRequested -> writes work; Approved and Archived -> writes 409 and reads work. Project soft delete -> normal routes 404, Admin nested audit with `includeDeleted=true` reads; dataset rows and files remain. Existing Phase 3 endpoints stay unchanged.
- Versioning and validation: validate, add a document, publish -> 409; revalidate and publish -> 200. Validate Passed at revision R, make storage object missing, validate again -> Failed at R, restore object, publish without rerun -> 409 because the latest run is Failed; rerun Passed and publish -> 200. A changed metadata with identical values does not bump revision; a changed value does. Discarded version 2 then create next version -> 3, never 2. Published version update/publish/doc/asset/validation -> 409; archive/deprecate guards and forbidden transitions return 409; no reopen route exists.
- Boundaries: upload valid `.csv`, `.jsonl` and `.txt` assets; assert asset rows exist, document count is unchanged, no document rows exist, no files are parsed, and `ContentRevision` bumped once per upload. Add documents only through JSON batch; assert assets and documents are independent.
- Document editing: create Draft documents, then PUT one with new text, changed optional fields and Persian/ZWNJ content; assert response has recalculated `characterCount` and `textHash`, stored text is exact, revision increased once, activity has `DocumentUpdated`, and old validation is stale. PUT with identical values still increments once. PUT on Published or Discarded returns 409; Viewer and project Reviewer get 403; global non-members get 403; mismatched version/document id returns 404; duplicate ExternalId returns 409. Two concurrent PUTs to the same document serialize and both succeed with two successful commits (revision +2 total); PUT and publish serialize so either update wins then publish sees stale revision (409), or publish wins then update gets 409.
- Raw assets and audit: multipart upload returns metadata/hash and never returns `storageKey`; download returns exact original bytes and safe headers (canonical content type, attachment, `nosniff`, `private, no-store`, RFC 5987 file name); parent/version/dataset mismatch returns 404; Draft asset is 403 to Viewer and 200 to project Reviewer; Published asset is 200 to Viewer; soft-deleted dataset asset is 404 to Owner and 200 to Admin with `includeDeleted=true`; non-admin `includeDeleted=true` is 403. Missing stored object returns 404 without path/key. Activity summaries contain no text or keys.
- Upload restrictions over HTTP: forbidden extensions and asset types, `.pdf`, `.html`, double extension, no extension, zero-byte, invalid UTF-8, NUL/control char, invalid JSON/JSONL start, text renamed `.zip`, valid `.zip` magic, uppercase extension accepted and stored lower-case, too many file parts and empty multipart rejected. Oversized handler path returns 400 detail `File`; server body limit path returns 413. A valid ZIP is never extracted.
- Upload failure and compensation: storage save failure creates no row and no revision; DB failure after save calls delete and leaves no orphan; failed compensation is logged and the maintenance scanner removes the old orphan after grace. Remove in Draft deletes row, bumps revision, deletes file after commit; failed post-commit delete leaves an orphan; no row points to a missing file. Scanner leaves soft-deleted dataset files untouched.
- Concurrent requests with separate clients: two create-version -> one 201 one 409 with sequential numbers; two publish -> one 200 one 409; publish vs add document/asset -> one succeeds and the other 409 with correct stale/published rule; validate vs content edit -> run revision always matches read and publish gate enforces the result; archive vs upload/add -> one state change wins and late upload compensation deletes its saved file; project submit vs dataset write and project delete vs dataset write serialize under the project lock; membership removal vs dataset write gives 403 after removal commits. Use bounded assertions and no timing-only sleep checks.
- OpenAPI contract test covers all new paths, methods, tags, flags and response codes; existing Phase 1-3 endpoint tests stay green.
- Cleanup: unique test users/projects/datasets and temp storage root per run; delete temp storage after the run.

### 13.5 Verification commands for implementation

Run `dotnet build apps/api/ZabanLab.sln`, unit tests and PostgreSQL integration tests after each milestone. Run storage/orphan tests with temporary roots outside the repository. Do not commit if any existing or new test fails. Report test counts and migration status after each commit. All 204 existing tests must remain unchanged and green.

## 14. Security, privacy and data-integrity considerations (revised)

### 14.1 Authorization

- Route policy requires authentication. Handlers resolve the effective actor from global Administrator status and project role/membership, then call `DatasetAccessRules`. They never pass a global Reviewer flag into the dataset rule engine and never call `ProjectAuthorization.RequirePermission(..., ProjectPermission.View)` for dataset reads, because Phase 3 that helper allows non-member global Reviewers to view project metadata. Phase 3 project rules and endpoints stay unchanged.
- A global Reviewer who is not a project member gets 403 on every dataset route. A global Researcher non-member also gets 403. A global Administrator gets full access, including audit reads. Project Owner, Collaborator, Reviewer and Viewer get only the rights in Section 4.2; project Reviewer is read-only, including Draft and Discarded history, and Viewer sees Published content only.
- `includeDeleted=true` and `GET /datasets/deleted` are Administrator-only. A non-admin request with `includeDeleted=true` gets 403 even when the resource is live. Admin audit can read full text and download raw files of a soft-deleted dataset; all other roles get 404 on normal routes. `includeDeleted` is not accepted on write routes.
- Error order is stable: 401 unauthenticated; 403 role or admin-audit denial; 404 missing or soft-deleted resource on normal routes, including mismatched parent ids; 409 role-allowed action blocked by project, dataset or version state.

### 14.2 Concurrency and transaction boundaries

- Every dataset write and membership change takes the PostgreSQL row lock on the parent project through `ExecuteWithProjectLockAsync`. EF execution strategy and change-tracker clearing follow the existing `ProjectWorkflowExecutor`. Reads take no lock.
- No DB transaction or project lock is held during upload file inspection and storage save. The metadata insert runs inside the lock with a full permission and state re-check. Removal deletes the DB row inside the lock and deletes the file only after commit.
- Validation and publish hold the project lock while reading version content and local storage file information. Phase 4 has only local disk storage, so this is bounded local metadata I/O, not network I/O. A future remote provider needs a latency review before use.
- Unique indexes are the final guard for version number, one Draft per dataset, external ID per version and storage key. Database constraint failures roll back and map to 409.

### 14.3 File storage security

- **Private location:** the local root is outside `wwwroot`, is never served by static files or an HTTP route, and is restricted to the application service account. Startup rejects a root inside the web root. The root stays out of git.
- **Safe keys and paths:** providers generate `assets/{yyyy}/{MM}/{guid:N}{ext}` with a random 128-bit identifier and no user text. Keys never come from clients and are never returned in DTOs, errors or logs. Every read, delete or path build validates the key format and rejects rooted keys, `..`, backslashes, NUL, alternate data streams and paths outside the root. Symlinks, reparse points and directory targets are rejected. Writes use a temp file and non-overwriting move.
- **Authorized download only:** the client sends asset id and route ids, never a key or path. Handlers load parent-scoped rows, authorize the role and version visibility, then open the file. Missing metadata or object returns 404 without a path or key. Response headers are attachment-only with a safe ASCII fallback and RFC 5987 file name, canonical content type, `X-Content-Type-Options: nosniff` and `Cache-Control: private, no-store`. No content is served inline. There is no public URL or signed URL in Phase 4.
- **Upload restrictions:** exactly one file part per request; default max 50 MiB (52,428,800 bytes) applied to actual streamed bytes; configured endpoint/form limit is max plus 64 KiB overhead. The per-type extension table in Section 9.2 is enforced and configuration can only narrow it. Client content type is ignored. Extension checks use the final lower-case extension from the sanitized display name. Filenames never touch path APIs.
- **Content inspection:** text files must be strict UTF-8 with optional BOM, no NUL and no C0 controls except tab/LF/CR; JSON/JSONL must start with `{` or `[` after BOM/whitespace; ZIP must have a valid ZIP magic header. Bytes are not rewritten or normalized. Inspection is streaming and bounded. CSV/TSV/JSON/JSONL rows and fields are not parsed or imported. ZIP files are opaque, never extracted or recursively inspected.
- **Limits and abuse resistance:** batch documents are capped at 500, document text at 100,000 characters, page size at 100, and the global rate limiter applies. PDF, HTML, SVG, script and executable extensions are rejected. Opaque ZIP files avoid zip-bomb expansion in Phase 4. No virus or malware scanner runs (Section 16).
- **Compensation and orphan cleanup:** upload failure before DB commit triggers one immediate best-effort delete. A failure or crash leaves an orphan object. Removal deletes the file only after the row commit. The local maintenance scanner deletes only objects older than `Storage:OrphanGraceHours` (default 24 hours) that have no matching asset row, including filtered-out soft-deleted rows in the reference check. It never deletes database rows. It runs by an explicit maintenance command, not a public endpoint or background timer in Phase 4.

### 14.4 Data integrity

- Upload streams compute SHA-256 and byte size. Documents store character count and SHA-256 over UTF-8 bytes. A document PUT recomputes both values and increments `ContentRevision` exactly once. Validation recomputes document hash/count from stored text and checks stored asset existence and size; optional provider hash mismatch is reported when available. Deep re-download/re-hash of assets is not done by default.
- `ContentRevision` increments exactly once for each committed metadata change, document change or asset change. Validation binds to `(DatasetVersionId, ContentRevision)`. Publish requires the latest run to be `Passed` with zero errors at the exact current revision, inside the same project-locked transaction as the status change. Any change after validation makes older reports stale.
- Version numbers are allocated inside the project lock and never reused. Published and Discarded versions are immutable by domain rules and handlers; Phase 4 adds no database trigger. Validation runs are immutable snapshots with capped issues (500) and full counts.

### 14.5 Privacy, retention and audit

- Persian corpus text and uploaded source files may contain personal data. Text and file bytes never appear in logs, activity summaries, error messages or audit entries. Logs use correlation ids, entity ids, counts and status codes. Storage keys and local paths are not logged or returned.
- Soft-deleted datasets retain versions, documents, assets, validation runs, activity and stored files indefinitely in Phase 4. They are hidden from members and normal routes (404), and only Admin audit can use `includeDeleted=true` or `GET /datasets/deleted`. There is no public dataset endpoint, anonymous download, restore or purge. A future retention/purge policy must remove DB rows and files together and be audited.
- Assets have no soft-delete flag. Draft removal hard-deletes the row and file. Discarded Draft content, Archived dataset content and soft-deleted dataset assets are retained and are never treated as orphans. Files referenced by soft-deleted datasets are kept by the scanner.
- `dataset_activities` is append-only and written in the same transaction as the change. Types cover dataset, version, document, asset, validation, status and soft-delete actions. `UpdatedAtUtc`/`UpdatedBy` exist on auditable entities. Actor user references use `SET NULL` on user removal so history stays.
- Phase 3 known token behavior remains: a deactivated user or a removed Administrator claim can stay valid in an access token until it expires (up to 60 minutes); ordinary refresh/session rules are unchanged. Project membership remains authoritative for dataset roles until the owner removes or changes it, even if a global role is later revoked (listed in Section 16).
- Existing error middleware keeps the same JSON contract for 400, 401, 403, 404 and 409; upload body limits may return 413. Storage failures are logged with ids and never expose local paths, keys or secrets.

## 15. Future compatibility with Python/FastAPI NLP services

The Python service is a separate process and must not read `ZabanLab` tables directly. Phase 4 prepares a stable contract for it:

- Stable identifiers: `DatasetId`, `DatasetVersionId`, immutable integer `VersionNumber`, `ContentRevision`, and lowercase SHA-256 hashes.
- Stable snapshot semantics: a Published `DatasetVersion` is immutable and has frozen document/asset references, counts and provenance. A future analysis job can reference `DatasetVersionId` only, never a mutable Draft. New draft work cannot change a published snapshot.
- Future API additions can expose a version manifest (metadata, document paging/search, asset download links or object-storage keys through an internal service credential). Phase 4 does not add that endpoint yet; the schema and DTOs already contain the keys needed for it.
- Storage abstraction lets Phase 5+ replace local storage with S3/MinIO/Azure or issue short-lived signed URLs without changing dataset rows or API DTO fields. `StorageProvider` + `StorageKey` are already persisted.
- Validation reports and stable issue codes give the future service a precondition check before processing. Validation does not call AI, and the future AI service must still validate its own input assumptions.
- Existing `TextAnalysisRecord` and `EvaluationRun` stay compatible. A future phase can add an optional `DatasetVersionId` FK to analysis/evaluation runs; Phase 4 does not alter them. Dataset documents can later feed analysis jobs through a mapper without duplicating text storage.
- Persian text is preserved exactly, including ZWNJ and mixed characters. Any normalization or tokenization belongs to a future NLP pipeline and must be explicit and reproducible, not hidden in storage.

## 16. Remaining risks and open questions

Decisions settled in Revision 2 (not open): global Reviewer non-members have no dataset access; project Reviewer members read Draft/Discarded history read-only; Viewer sees Published only; dataset writes return 409 during project UnderReview/Approved/Archived; assets are source-only and never auto-imported; Published and Discarded versions are immutable; neither Deprecated nor Archived datasets can be reopened; asset retention on soft delete is defined; upload type/size/content rules and compensation are defined. These are requirements for implementation, not options.

| # | Risk or open question | Current design position | Impact / follow-up |
|---|---|---|---|
| 1 | Synchronous validation holds the project lock and request | Validation runs in-request on a Draft, issue list capped at 500, local storage metadata checks only | Very large corpora or slow storage can increase latency and block other writes for the same project. A future background job or streaming check can reduce lock time without schema change. |
| 2 | New version starts empty | No clone endpoint; only provenance metadata copies from latest Published version | Large corpora must be re-added in document batches and assets re-uploaded. Confirm before implementation if a clone endpoint is needed soon; it is not in Phase 4 scope. |
| 3 | Orphan cleanup is manual in Phase 4 | Best-effort delete on failed upload; maintenance command with 24-hour grace; no background timer or public endpoint | A crash or failed compensation leaves unreferenced files until an operator runs the command. A future scheduled job or object-storage lifecycle can automate it. |
| 4 | No virus or malware scanner | Uploads restricted to allowlisted text/CSV/JSON/ZIP types; encoding, control-character and signature checks only; ZIP is opaque and not extracted | A valid-looking ZIP or text file with malicious content is not detected. Uploaders are authorized project members and downloads are authenticated; a future scanner or external quarantine can be added. |
| 5 | Deep asset hash verification is not default | Validation checks object existence and size; `asset.hash_mismatch` only when a provider returns a hash; upload computes SHA-256 | Local file corruption or replacement with same size can pass validation and be detected only by a future deep-verify option or backup check. |
| 6 | Local storage is single-instance | Root outside webroot, restricted permissions, no cloud SDK in Phase 4 | Multiple API instances need a shared volume or the future object-storage provider. Local disk backup, durability and capacity are deployment responsibilities. |
| 7 | Soft-deleted data and files are retained indefinitely | No restore or purge in Phase 4; Admin audit can read them; files stay referenced | Storage grows and personal data remains. A retention period and purge process for DB rows plus files are a business/legal decision for a later phase. |
| 8 | Global role revocation and token lifetime gaps from Phase 3 | Project membership stays authoritative until the owner changes it; access tokens can stay valid up to 60 minutes as in Phase 3 | A user who loses a global role or is deactivated may keep dataset access through membership or an old token for a short time. This preserves Phase 3 behavior; periodic rechecks or admin cleanup are future work. |
| 9 | Project delete does not mark dataset rows deleted | Phase 3 project soft delete hides datasets; Admin nested audit uses `includeDeleted=true`; `/datasets/deleted` lists only explicit dataset soft deletes | Restoring a project would expose its datasets again without extra work, but there is no project restore in Phase 3. Confirm whether a later phase should cascade dataset soft delete. |
| 10 | Project lock serializes all writes in one project | One row lock per project; document batches up to 500; document assets local only | High-volume ingest to one project cannot run writes in parallel across callers. Cross-project work is independent. Acceptable for expected research workloads; revisit if ingestion becomes heavy. |
| 11 | Published immutability is application-enforced | Domain rules, handlers and tests reject mutations; no database trigger | Direct database access or a bug could modify a Published row; validation detects document hash mismatch. Adding a trigger is deferred because it complicates migration and administration. |
| 12 | Dataset name uniqueness policy | Handler trims and compares case-insensitively within one project; unique partial index is case-sensitive final guard under the project lock | Confirm the exact case-folding and whitespace policy for deployment; name can be reused after soft delete. Low risk because dataset writes are serialized per project. |
| 13 | Combined project and dataset audit view | Dataset activity is a separate table and endpoint; project activity is unchanged | The UI must merge two feeds if it needs one timeline. This avoids changing Phase 3 DTOs and tests. |
| 14 | `EvaluationRun.DatasetName` and `TextAnalysisRecord` stay unlinked | No migration or FK change in Phase 4 | Future analysis/evaluation needs an explicit link to `DatasetVersionId`. Existing data and tests remain intact. |
| 15 | Valid upload extensions and size are deployment settings | Defaults: 50 MiB, `.csv,.tsv,.json,.jsonl,.txt,.md,.zip`; config can only narrow | Operations must align the endpoint/form limits, proxy timeouts and storage capacity with the chosen maximum. |

## 17. Proposed implementation sequence after approval

1. Domain model, access rules, validation codes and domain tests.
2. Application contracts, DTOs, storage interface, handlers and unit tests with fakes.
3. Infrastructure configurations, repositories, local storage, DI and EF migration `AddDatasets`.
4. API endpoints, Swagger metadata and OpenAPI contract test updates.
5. PostgreSQL integration and concurrency tests, including local storage temp-root tests.
6. Documentation updates (`README`, API, database, security, structure, decisions).

Each step builds, runs its relevant tests, keeps all existing tests green, and is committed separately on a new Phase 4 branch after approval. No branch is created during this design-only task.
