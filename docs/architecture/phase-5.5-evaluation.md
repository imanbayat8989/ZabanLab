# Phase 5.5 - Testing, Evaluation and Documentation

Status: implemented on `feature/phase-5-persian-nlp` (uncommitted working tree).
Date: 2026-12-28.

This document records the Phase 5.4 final remediation behavior and the Phase 5.5 evaluation
process. It complements `phase-5-persian-nlp-design.md` and `database.md`.

## 1. Phase 5.4 final architecture and lifecycle

The ASP.NET Core API is the system of record. Workers claim Pending analysis runs, or
Processing runs with an expired lease, inside a short PostgreSQL transaction using
`SELECT ... FOR UPDATE SKIP LOCKED` and PostgreSQL `clock_timestamp()`. Python FastAPI remains
stateless and never accesses PostgreSQL. Only Published dataset versions can be analyzed.

Lifecycle: `Pending -> Processing -> Completed | Failed`. Completed and Failed are terminal.
Every claim or expired-lease reclaim increments both `AttemptCount` and the monotonic
`LeaseGeneration` fencing token in the same row-locking transaction. The repository returns
the claimed run with its new token. Every lease-sensitive operation receives this token and
locks the `analysis_runs` row under this predicate:

- `Status = 'Processing'`
- `LockedBy = workerId`
- `LockedUntilUtc > clock_timestamp()`
- `LeaseGeneration = leaseToken`

A stale worker, including a worker that uses the same configured `WorkerId` as the new
owner, cannot write results, metadata, completion, failure or lease release. Transactions
stay short and no transaction is open during an HTTP call to Python.

Processing is resumable. A reclaimed worker verifies existing result rows against the input
snapshot and skips valid Completed documents without calling Python again. It never downgrades
a valid Completed result because of a later transient failure. Counters are always
recomputed from persisted authoritative result rows in the same transaction.

`SaveDocumentResultAsync` rejects a result whose `AnalysisRunId` differs from the requested
run. Python statistics are cross-checked against the response `originalText`,
`normalizedText`, and returned tokens using code-point counts, UTF-8 byte counts, Python
whitespace rules, ZWNJ preservation, decimal digit counts, token types, unique token/word
counts, line count and average word length before any row is persisted.

### 1.1 Lease fencing and recovery semantics

- A worker crash leaves the run Processing; when `LockedUntilUtc` expires another worker
  reclaims it with a new `LeaseGeneration`.
- Graceful cancellation releases the lease back to Pending while keeping stored metadata,
  results and the old generation; the next claim gets a new generation.
- A reclaimed run rebuilds `ClaimedRun` from persisted metadata, so pipeline version,
  service version, Python configuration hash and tokenizer metadata are not lost.
- Every stale operation returns `null` or `false`; it never overwrites the current owner's
  state.

### 1.2 Legacy migration compatibility policy

The input snapshot table was introduced after the first analysis-run migration. The policy
is:

- Legacy Pending/Processing runs without input snapshot rows: the worker reconstructs the
  snapshot deterministically from the immutable Published dataset version and its ordered
  documents, verifies `DatasetVersionId`, version number, Published status,
  `ContentRevision`, document count, identity order, hashes and any already stored result
  rows, then persists the snapshot atomically under the active lease.
- If reconstruction is not provably safe, the run fails closed with the dedicated code
  `analysis.legacy_snapshot_unavailable`. It never reports `analysis.input_changed` for this
  case.
- Legacy Completed and Failed runs remain queryable and their stored results are preserved.
- The unique `(AnalysisRunId, DocumentOrder)` index migration checks for duplicates first and
  stops with an actionable exception. It never deletes analysis results. Operator action:
  inspect the duplicate rows, resolve them manually according to local audit policy, then
  rerun the migration. The migration runs only through normal deployment controls; tests
  never run it against a real user database.

## 2. Phase 5.5 evaluation architecture

Evaluation code lives under `services/ai-service/evaluation/`, separate from production
request-processing modules under `app/api`. It imports the existing pure-Python pipeline
(`app.nlp.pipeline.PersianNlpPipeline`) and does not modify API routes, schemas, defaults or
dependencies. Only the Python standard library and existing project dependencies are used.

Layout:

```
services/ai-service/evaluation/
  __init__.py
  runner.py
  corpus/fa_eval_corpus_v1.json
  results/                  # generated JSON output, ignored by git
```

## 3. Evaluation corpus

`evaluation/corpus/fa_eval_corpus_v1.json` is version `1.0.0`.

- Source: original examples authored for ZabanLab Phase 5.5. No external corpus was copied.
- License: CC0-1.0.
- No personal, sensitive or copyrighted data is included.
- Expected normalized text, expected token texts and token types are included only where
  they were manually verified against the documented normalization and tokenization rules.
- Changes require a new corpus version and a `changelog` entry.

Covered categories: standard Persian, ZWNJ, Arabic Yeh/Kaf variants, mixed Persian/English,
Finglish, Persian and Latin digits, URLs and emails, punctuation and special characters,
emoji, diacritics and Tatweel, empty and whitespace-only input, and repeated tokens/stopword
examples.

## 4. Metric definitions and limitations

### 4.1 Correctness metrics

These compare pipeline output with manually verified corpus expectations. They are
**not** an independent NLP accuracy benchmark.

| Metric | Definition | Denominator | Limitation |
|---|---|---|---|
| `normalizationExactMatchRate` | Cases where `normalizedText` exactly equals `expectedNormalized` | Cases that contain `expectedNormalized` | Small curated corpus; exact match gives no partial credit |
| `tokenizationExactMatchRate` | Cases where token text sequence equals `expectedTokens`, and token type sequence equals `expectedTokenTypes` when present | Cases that contain `expectedTokens` | Only verified sequences; does not measure downstream task accuracy |

### 4.2 Consistency and integrity checks

These are internal consistency checks, not independent accuracy measurements. All use the
same counting conventions as the pipeline and the .NET validator: Unicode code points,
Python `str.isspace()` whitespace, ZWNJ as a non-whitespace character, decimal digits, and
token offsets in code points.

| Metric | Definition | Denominator | Interpretation |
|---|---|---|---|
| `characterCountConsistencyRate` | Statistics raw/normalized character counts and counts without whitespace equal recomputation | All processed cases | Must be 100% |
| `utf8ByteCountConsistencyRate` | Statistics raw/normalized UTF-8 byte counts equal recomputation (also requires character counts to match) | All processed cases | Must be 100% |
| `lineCountConsistencyRate` | `lineCount` equals 0 for empty normalized text, otherwise newline count + 1 | All processed cases | Must be 100% |
| `tokenCountConsistencyRate` | Token total, word count, per-type counts match the token list; indices are sequential and offsets slice the token text | All processed cases | Must be 100% |
| `uniqueTokenCountConsistencyRate` | Unique token and unique word counts match the token list | All processed cases | Must be 100% |
| `zwnjCountConsistencyRate` | Statistics ZWNJ count equals ZWNJ occurrences in normalized text | All processed cases | Must be 100% |
| `zwnjPreservationRate` | For cases whose input contains ZWNJ, normalized ZWNJ count equals raw count | Cases with input ZWNJ | Default pipeline preserves ZWNJ; must be 100% |
| `digitCountConsistencyRate` | Statistics digit count equals decimal-digit count in normalized text | All processed cases | Must be 100% |
| `expectedDigitCountRate` | Statistics digit count equals the verified `expectedDigitCount` | Cases with `expectedDigitCount` | Covers preservation and configured digit conversion |
| `urlEmailPreservationRate` | Each expected preserved URL/email appears unchanged in normalized text and as a token with the expected type | Expected preserved token entries | Must be 100% |
| `processing.successRate` | Cases where `pipeline.process` completed without an exception | All corpus cases | Failures are listed explicitly |

`statistics.sentenceCount` is not cross-validated by the runner because it uses the
pipeline's heuristic sentence splitter; this is a documented limitation. The pipeline's
original text check and .NET cross-field validation cover the same metric fields for worker
persistence.

### 4.3 Performance metrics

`performance.latencyMs` and `benchmark.cases` record wall-clock milliseconds around
`pipeline.process` with `time.perf_counter()`. Reported values: count, total, average,
median, and P95 (nearest-rank; `null` when count < 2). Benchmark inputs are generated from
repeated original text at small, medium, large (50,000 characters, inside the 100,000 API
limit), and mixed Persian/English sizes. Values depend on CPU, OS, Python build and warm-up
state; they are local observations, not production throughput claims.

## 5. Running the evaluation

Use PowerShell from the repository root:

```powershell
cd D:\Projects\ZabanLab\services\ai-service
.\.venv\Scripts\python.exe -m pytest -q
.\.venv\Scripts\python.exe evaluation\runner.py --output "$env:TEMP\zabanlab-evaluation-result.json"
```

Optional flags:

```powershell
.\.venv\Scripts\python.exe evaluation\runner.py `
  --corpus evaluation\corpus\fa_eval_corpus_v1.json `
  --output "$env:TEMP\zabanlab-evaluation-result.json" `
  --benchmark-iterations 5 `
  --minimum-normalization-rate 1.0 `
  --minimum-tokenization-rate 1.0
```

Exit codes: `0` acceptance passed, `1` processing/correctness/integrity/benchmark failure or
threshold violation, `2` corpus read/validation error.

### 5.1 Interpreting the output

The console prints pipeline version, corpus version, success rate, exact-match rates,
integrity rates, latency summaries and any failures. The JSON report contains:

- `pipelineVersion`, `corpusVersion`, `caseCount`, `runtime` (Python, platform, Hazm version)
- `processing.successRate`, `failures`
- `correctness.normalizationExactMatchRate`, `correctness.tokenizationExactMatchRate`
- `integrity.*` rate objects with `matched`, `total`, `rate`
- `performance.latencyMs`, `benchmark.cases`
- `cases` per-case checks and latency
- `acceptance.passed` and `acceptance.problems`

A green report shows the deterministic pipeline matches its verified examples and internal
metric invariants on this small corpus. It does not prove general NLP accuracy.

## 6. Reproducibility requirements

- Use the existing `.venv` and pinned `uv.lock`; do not upgrade dependencies without
  justification.
- Keep the corpus version and pipeline version in the report together.
- Any behavior change to normalization, tokenization, preprocessing, statistics or
  stop-word data requires a new pipeline version and corpus review.
- Do not commit `evaluation/results/`, `.venv`, `.env`, secrets or machine-specific
  benchmark artifacts.
- Record runtime information from the JSON report when comparing runs across machines.

## 7. Known limitations and future research

- The corpus is small, original and manually verified; it is not an external gold-standard
  benchmark and has no attribution annotations (NER, POS, syntax, sentiment).
- Only exact-match and internal consistency are measured; no model accuracy or F1 is claimed.
- Performance samples are small and local; no statistical significance or production-scale
  claims are made.
- `sentenceCount` relies on a heuristic and is not cross-validated by the runner.
- Future work: a larger licensed annotated corpus, comparative evaluation against other
  Persian normalizers/tokenizers, human adjudication workflows, CI integration for the
  runner, and production-scale load testing outside the local runner.
