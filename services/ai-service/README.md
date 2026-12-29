# ZabanLab AI Service

Internal service-to-service Persian NLP service for ZabanLab.

Status: **Milestone 5.2 Persian NLP engine implemented** (Python service only).
The Milestone 5.1 FastAPI foundation remains in place. The ASP.NET Core API,
database, workers and frontend are not changed in this milestone.

## Scope of 5.2

- Deterministic Persian normalization with the approved minimally destructive defaults.
- Persian-aware tokenization through an isolated Hazm adapter (pinned Hazm 0.12.1).
- Independent opt-in preprocessing options: digit conversion, diacritic removal,
  Tatweel removal, punctuation removal, stop-word removal and ASCII English
  lowercase conversion.
- Basic text statistics with explicit counting rules.
- Authenticated internal endpoints: `/api/v1/normalize`, `/api/v1/tokenize`,
  `/api/v1/statistics` and `/api/v1/process`.
- Unified pipeline version, applied configuration and deterministic configuration
  hash in every NLP response.
- Unit, API and golden-fixture tests. No database, no user accounts, no model
  training, no ASP.NET Core changes.

## Requirements

- Python 3.12 (`requires-python = ">=3.12,<3.14"`).
- `uv` 0.13 or newer.
- Runtime dependency pinned for NLP: `hazm==0.12.1` (resolved in `uv.lock`).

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
| GET | `/ready` | none | Readiness. Checks that the NLP pipeline can tokenize a probe. |
| GET | `/api/v1/info` | service Bearer | Service/contract/pipeline version information. |
| POST | `/api/v1/normalize` | service Bearer | Normalize text with approved defaults and optional switches. |
| POST | `/api/v1/tokenize` | service Bearer | Normalize and tokenize with code-point offsets. |
| POST | `/api/v1/statistics` | service Bearer | Basic statistics and optional top words. |
| POST | `/api/v1/process` | service Bearer | Unified pipeline result: text, tokens, statistics and configuration. |

The NLP request body is:

```json
{
  "text": "متن فارسی",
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

`options` is optional. Unknown option names or values are rejected.
`/api/v1/statistics` also accepts `includeTopWords` (default `false`) and
`topWordsLimit` (default `20`, range `1..100`).

Validation policy:

- `text` is required and must contain at least one non-whitespace character.
- Empty or whitespace-only text returns `422 request.validation_failed`.
- Text longer than `AI_MAX_TEXT_LENGTH` (default `100000` code points) returns
  `422 request.validation_failed` with `type: "too_long"`.
- Invalid option values and invalid payloads return the same error shape.
- Errors never echo the input text, service key, configuration values or stack traces.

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
- All four NLP routes reuse the existing Bearer dependency. There is no second
  authentication mechanism.
- This service key is separate from ZabanLab user JWT authentication. The Python
  service never accepts user tokens and has no user or project model.

## Normalization policy

Defaults are minimally destructive:

| Feature | Default |
|---|---|
| Unicode normalization | NFC |
| Arabic Yeh (U+064A) | Maps to Persian Yeh (U+06CC) |
| Arabic Kaf (U+0643) | Maps to Persian Kaf (U+06A9) |
| ZWNJ (U+200C) | Preserve |
| Repeated whitespace | Collapse |
| Leading/trailing whitespace | Trim |
| Digit scripts | Preserve |
| Diacritics | Preserve |
| Tatweel (U+0640) | Preserve |
| Punctuation | Preserve |
| URLs and emails | Preserve |
| Emojis | Preserve |
| English and Finglish | Preserve |
| Stop words | Preserve |
| English lowercase | Disabled |

No other character mapping is applied by default. Arabic letters such as `ة`,
`أ`, `إ`, `ؤ`, `ئ`, `ٱ`, `ۀ` and `ە` stay unchanged.

Optional transformations are independent and all off by default:

- `digitPolicy`: `preserve`, `latin`, `persian` or `arabic`. Covers ASCII,
  Persian (U+06F0..U+06F9) and Arabic-Indic (U+0660..U+0669) digits.
- `removeDiacritics`: removes Arabic combining marks, harakat and Quranic
  annotation signs in U+0610..U+061A, U+064B..U+065F, U+0670 and U+06D6..U+06ED.
- `removeTatweel`: removes U+0640.
- `removePunctuation`: replaces Unicode Punctuation characters with a space, then
  applies the selected whitespace mode. ZWNJ, emojis and symbols are not
  punctuation. The operation applies to the whole text, including punctuation in
  URLs or emails when enabled.
- `removeStopWords`: removes exact word tokens from the curated Persian list in
  `app/nlp/data/stopwords_fa.py` and normalizes whitespace around removed words.
  The list scope is common Persian function words only. It is not an exhaustive
  dictionary and it is part of the pipeline version.
- `lowercaseEnglish`: lowercases ASCII `A..Z` only. It applies to English words,
  Finglish and also ASCII letters inside URLs or emails when enabled. Persian and
  other scripts are unchanged.
- `whitespaceMode`: `collapse` (default) or `preserve`. Both convert CRLF/CR to
  LF and trim leading/trailing whitespace. `collapse` converts runs of spaces,
  tabs and form/vertical whitespace inside each line to one space and strips line
  edges. `preserve` keeps internal spacing and tabs. Newlines are never removed.

Original input text is always returned separately as `originalText`. The service
never modifies stored dataset documents.

## NLP modules

Pure Python NLP code lives in `app/nlp/` and does not import FastAPI, HTTP classes
or application settings:

| Module | Purpose |
|---|---|
| `config.py` | Option enums/models, tokenizer metadata, configuration hash. |
| `normalizer.py` | Deterministic character and whitespace normalization. |
| `tokenizer.py` | Special-token shielding, Hazm adapter use, token typing, offsets, sentence split. |
| `preprocessor.py` | Opt-in exact stop-word removal. |
| `statistics.py` | Basic statistics with explicit counting rules. |
| `pipeline.py` | Unified orchestration and result models. |
| `adapters/hazm_adapter.py` | The only module that imports Hazm. |
| `models/` | Token, statistics and result models. |
| `data/stopwords_fa.py` | Curated Persian stop-word list. |
| `version.py` | Explicit pipeline and adapter versions. |

## Tokenization

Tokenization uses `hazm.WordTokenizer` through `HazmWordTokenizerAdapter`.
Hazm-specific code is isolated in that adapter. The evaluated Hazm output showed
two behaviors that the wrapper corrects:

- Hazm splits URLs and email addresses at punctuation. The wrapper detects URLs,
  emails, mentions and hashtags first and keeps each as one token.
- Hazm attaches an emoji adjacent to a word to that word. The wrapper detects
  emojis first, so `خوشحال😊` becomes two tokens (`خوشحال` word and `😊` emoji).
  ZWJ emoji sequences such as `👨‍👩‍👧` stay one emoji token.

Token fields are `index`, `text`, `type`, `start` and `end`. Offsets are Unicode
code-point indexes in the normalized text and `end` is exclusive. Token types are
`word`, `number`, `punctuation`, `url`, `email`, `mention`, `hashtag`, `emoji` and
`symbol`. Whitespace is never a token. Trailing punctuation after a URL is kept
as a separate punctuation token.

Hazm keeps Persian ZWNJ words as one token (`می‌رود`). Dates such as
`2026-12-24` are split by Hazm into number and hyphen tokens; decimal numbers such
as `3.14` stay one number token.

Sentence counting uses a small deterministic heuristic in `tokenizer.py`:
sentence terminators `. ! ? ؟ ۔ …` and newlines end a sentence; terminators
inside URLs, emails, mentions and hashtags are ignored; a dot between digits is
not a boundary; runs such as `...` count as one boundary.

## Statistics definitions

All character counts use Unicode code points (Python `len`), not UTF-16 units.
ZWNJ counts as a character and is not whitespace. An emoji sequence counts each
of its code points.

| Metric | Definition |
|---|---|
| `rawCharacterCount` | Code points in `originalText`. |
| `rawCharacterCountWithoutWhitespace` | Code points in `originalText` where `str.isspace()` is false. ZWNJ and punctuation count. |
| `rawUtf8ByteCount` | UTF-8 bytes of `originalText`. |
| `normalizedCharacterCount` | Code points in `normalizedText` after all enabled options. |
| `normalizedCharacterCountWithoutWhitespace` | Code points in `normalizedText` where `str.isspace()` is false. |
| `normalizedUtf8ByteCount` | UTF-8 bytes of `normalizedText`. |
| `lineCount` | Number of lines in `normalizedText`; 0 for empty text. |
| `sentenceCount` | Non-empty sentences from the heuristic sentence splitter. |
| `tokenCount` | All tokens after optional stop-word removal. |
| `wordTokenCount` | Tokens of type `word`. ZWNJ words are one word token. URLs, emails, numbers, punctuation, emojis and symbols are excluded. |
| `uniqueTokenCount` | Distinct token texts across all token types, case-sensitive. |
| `uniqueWordCount` | Distinct `word` token texts, case-sensitive. |
| `averageWordLength` | Mean code-point length of `word` tokens, including internal ZWNJ. Rounded to 4 decimal places. `null` when there are no word tokens. |
| `punctuationTokenCount` | Tokens of type `punctuation`. |
| `numberTokenCount` | Tokens of type `number`. |
| `urlTokenCount` | Tokens of type `url`. |
| `emailTokenCount` | Tokens of type `email`. |
| `mentionTokenCount` | Tokens of type `mention`. |
| `hashtagTokenCount` | Tokens of type `hashtag`. |
| `emojiTokenCount` | Tokens of type `emoji`. |
| `symbolTokenCount` | Tokens of type `symbol`. |
| `zwnjCount` | U+200C occurrences in `normalizedText`. |
| `digitCount` | Unicode decimal digit (`str.isdecimal()`) characters in `normalizedText`, including digits inside URLs or emails. |
| `topWords` | Empty unless `includeTopWords` is true. Word tokens sorted by count descending, then text ascending, limited by `topWordsLimit`. |

Token and word counts always match the tokens returned by `/tokenize` and
`/process` for the same input and options.

## API examples

Request:

```json
POST /api/v1/process
{
  "text": "  كتاب هاي من ۱۲۳ نفر هستند و مي‌روند به خانه.  ",
  "options": {}
}
```

Response (abridged; actual response also includes `originalText` and full
`appliedConfiguration`):

```json
{
  "originalText": "  كتاب هاي من ۱۲۳ نفر هستند و مي‌روند به خانه.  ",
  "normalizedText": "کتاب های من ۱۲۳ نفر هستند و می‌روند به خانه.",
  "pipelineVersion": "persian_standard-1.0.0",
  "serviceVersion": "0.1.0",
  "configurationHash": "b624271280bbb9e417773ef9eb1f29105f932baa8649ca95a7e9fffdf75d9128",
  "appliedSteps": ["unicode_nfc", "arabic_yeh_kaf_map", "whitespace_collapse"],
  "appliedConfiguration": {
    "normalization": {
      "whitespaceMode": "collapse",
      "digitPolicy": "preserve",
      "removeDiacritics": false,
      "removeTatweel": false,
      "removePunctuation": false,
      "removeStopWords": false,
      "lowercaseEnglish": false
    },
    "tokenizer": {
      "implementation": "hazm",
      "version": "0.12.1",
      "adapterVersion": "1"
    }
  },
  "tokens": [
    {"index": 0, "text": "کتاب", "type": "word", "start": 0, "end": 4},
    {"index": 1, "text": "های", "type": "word", "start": 5, "end": 8},
    {"index": 2, "text": "من", "type": "word", "start": 9, "end": 11},
    {"index": 3, "text": "۱۲۳", "type": "number", "start": 12, "end": 15}
  ],
  "statistics": {
    "rawCharacterCount": 48,
    "rawCharacterCountWithoutWhitespace": 35,
    "normalizedCharacterCount": 44,
    "normalizedCharacterCountWithoutWhitespace": 35,
    "lineCount": 1,
    "sentenceCount": 1,
    "tokenCount": 11,
    "wordTokenCount": 9,
    "uniqueTokenCount": 11,
    "uniqueWordCount": 9,
    "averageWordLength": 3.4444,
    "punctuationTokenCount": 1,
    "numberTokenCount": 1,
    "urlTokenCount": 0,
    "emailTokenCount": 0,
    "emojiTokenCount": 0,
    "zwnjCount": 1,
    "digitCount": 3,
    "topWords": []
  }
}
```

The response above is abridged: the real token and statistics objects include all
fields defined in the schemas, and `tokens` lists every token.

## Versioning and reproducibility

The pipeline version is `persian_standard-1.0.0`. Every NLP response records:

- `pipelineVersion`.
- `appliedConfiguration.normalization` (resolved options, including defaults).
- `appliedConfiguration.tokenizer` (`implementation: "hazm"`, pinned `version` and
  `adapterVersion`).
- `configurationHash`, a lower-case SHA-256 of canonical JSON containing the
  pipeline version, normalization options and tokenizer metadata.

The same input and options produce deterministic results for the pinned
dependencies. Any behavior change to normalization, tokenization, preprocessing,
statistics or the stop-word list requires a new pipeline version.

## Configuration

Environment variables use the `AI_` prefix. See `.env.example` for placeholders.

| Variable | Default | Purpose |
|---|---|---|
| `AI_ENVIRONMENT` | `development` | `development`, `test` or `production` |
| `AI_LOG_LEVEL` | `INFO` | `DEBUG`, `INFO`, `WARNING`, `ERROR` or `CRITICAL` |
| `AI_SERVICE_VERSION` | `0.1.0` | Service version reported by health/info |
| `AI_CONTRACT_VERSION` | `1` | Internal API contract version |
| `AI_PIPELINE_VERSION` | `persian_standard-1.0.0` | Pipeline version reported by health/info/ready; keep equal to the code pipeline version |
| `AI_SERVICE_API_KEY` | empty | Shared service Bearer key (required outside dev/test) |
| `AI_MAX_TEXT_LENGTH` | `100000` | Maximum input text length in code points |
| `AI_MAX_BATCH_ITEMS` | `100` | Reserved for a later milestone; no batch route in 5.2 |
| `AI_MAX_BATCH_CHARACTERS` | `1000000` | Reserved for a later milestone; no batch route in 5.2 |

## Error shape

All errors use this JSON shape:

```json
{
  "error": {
    "code": "request.validation_failed",
    "message": "The request is invalid.",
    "details": {
      "errors": [
        {
          "location": ["body", "text"],
          "message": "Text must not be empty or whitespace-only.",
          "type": "value_error"
        }
      ]
    },
    "correlationId": "abc123"
  }
}
```

`details` appears only when present. Responses never include stack traces,
document text, configuration values or secrets.

## Docker

Build and run from the service directory:

```powershell
docker build -t zabanlab-ai-service:0.1.0 .
docker run --rm -p 127.0.0.1:8000:8000 -e AI_SERVICE_API_KEY=<long-random-key> zabanlab-ai-service:0.1.0
```

The image runs as a non-root user and exposes port 8000 inside the container.
`uv sync --frozen --no-dev` installs the pinned Hazm dependency from `uv.lock`.
Docker was not available on the implementation machine, so the 5.2 image has not
been built or run there. The service must stay on the private Docker network and
must not be published publicly.

## Known limitations

- The stop-word list is a small curated Persian set, not an exhaustive dictionary.
- Sentence counting is heuristic; abbreviations and uncommon punctuation can
  affect the count.
- Hazm splits some date-like strings at hyphens.
- Optional destructive switches apply to the whole text, including URLs and
  emails, when enabled.
- There is no batch endpoint, no ASP.NET Core integration, no database/AnalysisRun
  work and no model training in 5.2.
