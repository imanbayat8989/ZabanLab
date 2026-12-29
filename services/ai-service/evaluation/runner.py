"""Reproducible evaluation runner for the deterministic Persian NLP pipeline.

The runner reads a version-controlled corpus, executes the existing pipeline without
changing production API behavior, prints a human-readable summary and writes a JSON report.
It exits non-zero when processing fails or a mandatory correctness or integrity threshold
is not met.
"""

from __future__ import annotations

import argparse
import json
import platform
import statistics
import sys
import time
from dataclasses import dataclass
from importlib import metadata
from pathlib import Path
from typing import Any

SERVICE_ROOT = Path(__file__).resolve().parents[1]
if str(SERVICE_ROOT) not in sys.path:
    sys.path.insert(0, str(SERVICE_ROOT))

from app.nlp.config import NormalizationOptions  # noqa: E402
from app.nlp.pipeline import PersianNlpPipeline  # noqa: E402
from app.nlp.version import PIPELINE_VERSION  # noqa: E402

KNOWN_TOKEN_TYPES = {
    "word",
    "number",
    "punctuation",
    "url",
    "email",
    "mention",
    "hashtag",
    "emoji",
    "symbol",
}

REQUIRED_CATEGORIES = {
    "standard",
    "zwnj",
    "arabic_yeh_kaf",
    "mixed_persian_english",
    "finglish",
    "digits",
    "url_email",
    "punctuation",
    "emoji",
    "diacritics_tatweel",
    "empty_whitespace",
    "repeated_stopwords",
}


class CorpusError(ValueError):
    """Raised when the evaluation corpus is malformed."""


@dataclass(frozen=True)
class Rate:
    matched: int
    total: int

    @property
    def value(self) -> float | None:
        if self.total == 0:
            return None
        return self.matched / self.total

    def as_dict(self) -> dict[str, Any]:
        return {
            "matched": self.matched,
            "total": self.total,
            "rate": self.value,
        }


def load_corpus(path: Path) -> dict[str, Any]:
    """Load and validate an evaluation corpus file."""

    try:
        corpus = json.loads(path.read_text(encoding="utf-8"))
    except (OSError, json.JSONDecodeError) as exception:
        raise CorpusError(f"Cannot read corpus {path}: {exception}") from exception

    return validate_corpus(corpus)


def validate_corpus(corpus: Any) -> dict[str, Any]:
    """Validate the minimal corpus structure and return the corpus."""

    if not isinstance(corpus, dict):
        raise CorpusError("The corpus root must be a JSON object.")

    for key in ("corpusVersion", "name", "license", "source", "cases"):
        if key not in corpus:
            raise CorpusError(f"The corpus is missing required field '{key}'.")

    cases = corpus["cases"]

    if not isinstance(cases, list) or not cases:
        raise CorpusError("The corpus must contain at least one case.")

    seen_ids: set[str] = set()
    categories: set[str] = set()

    for index, case in enumerate(cases):
        if not isinstance(case, dict):
            raise CorpusError(f"Case at index {index} must be an object.")

        case_id = case.get("id")

        if not isinstance(case_id, str) or not case_id:
            raise CorpusError(f"Case at index {index} has no valid id.")

        if case_id in seen_ids:
            raise CorpusError(f"Duplicate case id '{case_id}'.")

        seen_ids.add(case_id)

        category = case.get("category")
        if not isinstance(category, str) or not category:
            raise CorpusError(f"Case '{case_id}' has no valid category.")

        categories.add(category)

        if not isinstance(case.get("text"), str):
            raise CorpusError(f"Case '{case_id}' has no string text.")

        if "expectedNormalized" in case and not isinstance(case["expectedNormalized"], str):
            raise CorpusError(f"Case '{case_id}' has invalid expectedNormalized.")

        if "expectedTokens" in case and (
            not isinstance(case["expectedTokens"], list)
            or not all(isinstance(token, str) for token in case["expectedTokens"])
        ):
            raise CorpusError(f"Case '{case_id}' has invalid expectedTokens.")

        if "expectedTokenTypes" in case:
            token_types = case["expectedTokenTypes"]
            if (
                not isinstance(token_types, list)
                or not all(isinstance(token_type, str) for token_type in token_types)
                or len(token_types) != len(case.get("expectedTokens", []))
            ):
                raise CorpusError(f"Case '{case_id}' has invalid expectedTokenTypes.")

        if "expectedDigitCount" in case:
            expected_digit_count = case["expectedDigitCount"]
            if (
                isinstance(expected_digit_count, bool)
                or not isinstance(expected_digit_count, int)
                or expected_digit_count < 0
            ):
                raise CorpusError(f"Case '{case_id}' has invalid expectedDigitCount.")

        if "expectedPreservedTokens" in case:
            preserved_tokens = case["expectedPreservedTokens"]
            if (
                not isinstance(preserved_tokens, list)
                or not all(
                    isinstance(entry, dict)
                    and isinstance(entry.get("text"), str)
                    and entry["text"]
                    and isinstance(entry.get("type"), str)
                    and entry["type"] in KNOWN_TOKEN_TYPES
                    for entry in preserved_tokens
                )
            ):
                raise CorpusError(f"Case '{case_id}' has invalid expectedPreservedTokens.")

        if "options" in case:
            options = case["options"]
            if not isinstance(options, dict):
                raise CorpusError(f"Case '{case_id}' has invalid options.")

            try:
                NormalizationOptions(**options)
            except Exception as exception:  # pydantic validation errors are corpus errors
                raise CorpusError(f"Case '{case_id}' has invalid options: {exception}") from exception

    missing = REQUIRED_CATEGORIES - categories
    if missing:
        raise CorpusError(f"The corpus is missing required categories: {sorted(missing)}")

    return corpus


def _is_whitespace(character: str) -> bool:
    return character.isspace()


def _recompute(
    raw_text: str,
    normalized_text: str,
    tokens: list[Any],
) -> dict[str, Any]:
    type_counts = {token_type: 0 for token_type in KNOWN_TOKEN_TYPES}

    for token in tokens:
        if token.type.value in type_counts:
            type_counts[token.type.value] += 1

    word_tokens = [token for token in tokens if token.type.value == "word"]
    lines = normalized_text.split("\n") if normalized_text else []

    return {
        "rawCharacterCount": len(raw_text),
        "rawCharacterCountWithoutWhitespace": sum(
            1 for character in raw_text if not _is_whitespace(character)
        ),
        "rawUtf8ByteCount": len(raw_text.encode("utf-8")),
        "normalizedCharacterCount": len(normalized_text),
        "normalizedCharacterCountWithoutWhitespace": sum(
            1 for character in normalized_text if not _is_whitespace(character)
        ),
        "normalizedUtf8ByteCount": len(normalized_text.encode("utf-8")),
        "lineCount": len(lines),
        "tokenCount": len(tokens),
        "wordTokenCount": len(word_tokens),
        "uniqueTokenCount": len({token.text for token in tokens}),
        "uniqueWordCount": len({token.text for token in word_tokens}),
        "punctuationTokenCount": type_counts["punctuation"],
        "numberTokenCount": type_counts["number"],
        "urlTokenCount": type_counts["url"],
        "emailTokenCount": type_counts["email"],
        "mentionTokenCount": type_counts["mention"],
        "hashtagTokenCount": type_counts["hashtag"],
        "emojiTokenCount": type_counts["emoji"],
        "symbolTokenCount": type_counts["symbol"],
        "zwnjCount": normalized_text.count("\u200c"),
        "digitCount": sum(1 for character in normalized_text if character.isdecimal()),
    }


def evaluate_corpus(corpus: dict[str, Any], pipeline: PersianNlpPipeline) -> dict[str, Any]:
    """Run all corpus cases through the pipeline and compute correctness and integrity rates."""

    cases = corpus["cases"]
    failures: list[dict[str, Any]] = []
    case_results: list[dict[str, Any]] = []

    normalization = Rate(0, 0)
    tokenization = Rate(0, 0)
    character_counts = Rate(0, 0)
    byte_counts = Rate(0, 0)
    line_counts = Rate(0, 0)
    token_counts = Rate(0, 0)
    unique_token_counts = Rate(0, 0)
    zwnj_counts = Rate(0, 0)
    digit_counts = Rate(0, 0)
    zwnj_preservation = Rate(0, 0)
    expected_digit_counts = Rate(0, 0)
    preserved_tokens = Rate(0, 0)

    latencies_ms: list[float] = []

    for case in cases:
        case_id = case["id"]
        options = NormalizationOptions(**case.get("options", {}))
        text = case["text"]
        started = time.perf_counter()

        try:
            result = pipeline.process(text, options)
        except Exception as exception:  # noqa: BLE001 - report every pipeline failure
            failures.append(
                {
                    "caseId": case_id,
                    "stage": "process",
                    "error": f"{type(exception).__name__}: {exception}",
                }
            )
            continue

        latencies_ms.append((time.perf_counter() - started) * 1000.0)
        checks: dict[str, bool] = {}
        recomputed = _recompute(text, result.normalizedText, result.tokens)
        statistics = result.statistics
        statistics_fields = (
            "rawCharacterCount",
            "rawCharacterCountWithoutWhitespace",
            "rawUtf8ByteCount",
            "normalizedCharacterCount",
            "normalizedCharacterCountWithoutWhitespace",
            "normalizedUtf8ByteCount",
        )

        character_fields = (
            "rawCharacterCount",
            "rawCharacterCountWithoutWhitespace",
            "normalizedCharacterCount",
            "normalizedCharacterCountWithoutWhitespace",
        )
        character_ok = all(
            getattr(statistics, field) == recomputed[field] for field in character_fields
        )
        byte_ok = (
            statistics.rawUtf8ByteCount == recomputed["rawUtf8ByteCount"]
            and statistics.normalizedUtf8ByteCount == recomputed["normalizedUtf8ByteCount"]
            and all(
                getattr(statistics, field) == recomputed[field]
                for field in statistics_fields
            )
        )
        line_ok = statistics.lineCount == recomputed["lineCount"]
        token_fields = (
            "tokenCount",
            "wordTokenCount",
            "punctuationTokenCount",
            "numberTokenCount",
            "urlTokenCount",
            "emailTokenCount",
            "mentionTokenCount",
            "hashtagTokenCount",
            "emojiTokenCount",
            "symbolTokenCount",
        )
        token_ok = all(
            getattr(statistics, field) == recomputed[field] for field in token_fields
        ) and all(token.index == index for index, token in enumerate(result.tokens)) and all(
            result.normalizedText[token.start : token.end] == token.text
            for token in result.tokens
        )
        unique_ok = (
            statistics.uniqueTokenCount == recomputed["uniqueTokenCount"]
            and statistics.uniqueWordCount == recomputed["uniqueWordCount"]
        )
        zwnj_ok = statistics.zwnjCount == recomputed["zwnjCount"]
        digit_ok = statistics.digitCount == recomputed["digitCount"]

        character_counts = _bump(character_counts, character_ok)
        byte_counts = _bump(byte_counts, byte_ok)
        line_counts = _bump(line_counts, line_ok)
        token_counts = _bump(token_counts, token_ok)
        unique_token_counts = _bump(unique_token_counts, unique_ok)
        zwnj_counts = _bump(zwnj_counts, zwnj_ok)
        digit_counts = _bump(digit_counts, digit_ok)

        checks["characterCounts"] = character_ok
        checks["byteCounts"] = byte_ok
        checks["lineCount"] = line_ok
        checks["tokenCounts"] = token_ok
        checks["uniqueTokenCounts"] = unique_ok
        checks["zwnjCount"] = zwnj_ok
        checks["digitCount"] = digit_ok

        if text.count("\u200c") > 0:
            preserved = result.normalizedText.count("\u200c") == text.count("\u200c")
            zwnj_preservation = _bump(zwnj_preservation, preserved)
            checks["zwnjPreserved"] = preserved

        if "expectedDigitCount" in case:
            matched = statistics.digitCount == case["expectedDigitCount"]
            expected_digit_counts = _bump(expected_digit_counts, matched)
            checks["expectedDigitCount"] = matched

        if "expectedPreservedTokens" in case:
            for expected in case["expectedPreservedTokens"]:
                matched = expected["text"] in result.normalizedText and any(
                    token.text == expected["text"] and token.type.value == expected["type"]
                    for token in result.tokens
                )
                preserved_tokens = _bump(preserved_tokens, matched)
                checks[f"preserved:{expected['text']}"] = matched

        if "expectedNormalized" in case:
            matched = result.normalizedText == case["expectedNormalized"]
            normalization = _bump(normalization, matched)
            checks["normalizationExactMatch"] = matched

        if "expectedTokens" in case:
            actual_tokens = [token.text for token in result.tokens]
            actual_types = [token.type.value for token in result.tokens]
            matched = actual_tokens == case["expectedTokens"]
            if "expectedTokenTypes" in case:
                matched = matched and actual_types == case["expectedTokenTypes"]
            tokenization = _bump(tokenization, matched)
            checks["tokenizationExactMatch"] = matched

        case_results.append(
            {
                "id": case_id,
                "category": case["category"],
                "checks": checks,
                "latencyMs": round(latencies_ms[-1], 4),
            }
        )

    success = Rate(len(cases) - len(failures), len(cases))

    return {
        "pipelineVersion": PIPELINE_VERSION,
        "corpusVersion": corpus["corpusVersion"],
        "caseCount": len(cases),
        "processing": {
            "successRate": success.as_dict(),
            "failureCount": len(failures),
        },
        "correctness": {
            "normalizationExactMatchRate": normalization.as_dict(),
            "tokenizationExactMatchRate": tokenization.as_dict(),
        },
        "integrity": {
            "characterCountConsistencyRate": character_counts.as_dict(),
            "utf8ByteCountConsistencyRate": byte_counts.as_dict(),
            "lineCountConsistencyRate": line_counts.as_dict(),
            "tokenCountConsistencyRate": token_counts.as_dict(),
            "uniqueTokenCountConsistencyRate": unique_token_counts.as_dict(),
            "zwnjCountConsistencyRate": zwnj_counts.as_dict(),
            "digitCountConsistencyRate": digit_counts.as_dict(),
            "zwnjPreservationRate": zwnj_preservation.as_dict(),
            "expectedDigitCountRate": expected_digit_counts.as_dict(),
            "urlEmailPreservationRate": preserved_tokens.as_dict(),
        },
        "performance": {
            "latencyMs": summarize_latencies(latencies_ms),
        },
        "failures": failures,
        "cases": case_results,
    }


def _bump(rate: Rate, matched: bool) -> Rate:
    return Rate(rate.matched + (1 if matched else 0), rate.total + 1)


def percentile(values: list[float], percentage: float) -> float:
    """Nearest-rank percentile for a non-empty list of floats."""

    ordered = sorted(values)
    rank = max(1, int(round((percentage / 100.0) * len(ordered) + 0.5 - 1e-9)))
    return ordered[min(rank, len(ordered)) - 1]


def summarize_latencies(values: list[float]) -> dict[str, Any]:
    if not values:
        return {"count": 0, "totalMs": 0.0, "averageMs": None, "medianMs": None, "p95Ms": None}

    return {
        "count": len(values),
        "totalMs": round(sum(values), 4),
        "averageMs": round(sum(values) / len(values), 4),
        "medianMs": round(statistics.median(values), 4),
        "p95Ms": round(percentile(values, 95), 4) if len(values) >= 2 else None,
    }


def run_benchmark(
    pipeline: PersianNlpPipeline,
    iterations: int,
) -> dict[str, Any]:
    """Measure representative inputs without modifying production API behavior."""

    base = "سلام دنیا. این یک جمله آزمایشی برای سنجش سرعت پردازش فارسی است. "
    mixed = "سلام دنیا. Hello world 123. این متن شامل English و ۱۲۳ عدد است. "
    inputs = {
        "small_persian": base.strip(),
        "medium_persian": (base * 45).strip(),
        "large_persian": (base * 1100).strip()[:50000],
        "mixed_persian_english": (mixed * 40).strip(),
    }
    results: dict[str, Any] = {}

    for name, text in inputs.items():
        latencies: list[float] = []
        failures = 0

        for _ in range(max(1, iterations)):
            started = time.perf_counter()
            try:
                pipeline.process(text, NormalizationOptions())
            except Exception:  # noqa: BLE001 - benchmark reports failures explicitly
                failures += 1
                continue
            latencies.append((time.perf_counter() - started) * 1000.0)

        summary = summarize_latencies(latencies)
        summary.update(
            {
                "characters": len(text),
                "iterations": max(1, iterations),
                "failures": failures,
            }
        )
        results[name] = summary

    return results


def acceptance_failures(
    report: dict[str, Any],
    *,
    minimum_normalization_rate: float,
    minimum_tokenization_rate: float,
) -> list[str]:
    problems: list[str] = []

    if report["processing"]["failureCount"] > 0:
        problems.append(
            f"{report['processing']['failureCount']} case(s) failed to process."
        )

    correctness = report["correctness"]
    normalization = correctness["normalizationExactMatchRate"]
    if normalization["total"] == 0:
        problems.append("The corpus has no verified normalization expectations.")
    elif normalization["rate"] < minimum_normalization_rate:
        problems.append(
            f"Normalization exact-match rate {normalization['rate']} is below "
            f"{minimum_normalization_rate}."
        )

    tokenization = correctness["tokenizationExactMatchRate"]
    if tokenization["total"] == 0:
        problems.append("The corpus has no verified tokenization expectations.")
    elif tokenization["rate"] < minimum_tokenization_rate:
        problems.append(
            f"Tokenization exact-match rate {tokenization['rate']} is below "
            f"{minimum_tokenization_rate}."
        )

    for name, rate in report["integrity"].items():
        if rate["total"] == 0:
            continue
        if rate["rate"] < 1.0:
            problems.append(f"Integrity check '{name}' failed for some cases.")

    for name, result in report["benchmark"]["cases"].items():
        if result["failures"] > 0:
            problems.append(f"Benchmark input '{name}' failed {result['failures']} time(s).")

    return problems


def runtime_information() -> dict[str, Any]:
    try:
        hazm_version = metadata.version("hazm")
    except metadata.PackageNotFoundError:
        hazm_version = None

    return {
        "pythonVersion": platform.python_version(),
        "pythonImplementation": platform.python_implementation(),
        "platform": platform.platform(),
        "hazmVersion": hazm_version,
    }


def build_report(
    corpus: dict[str, Any],
    pipeline: PersianNlpPipeline,
    benchmark_iterations: int,
) -> dict[str, Any]:
    report = evaluate_corpus(corpus, pipeline)
    report["benchmark"] = {
        "iterationsPerInput": max(1, benchmark_iterations),
        "cases": run_benchmark(pipeline, benchmark_iterations),
    }
    report["runtime"] = runtime_information()
    return report


def print_summary(report: dict[str, Any], output_path: Path | None) -> None:
    processing = report["processing"]
    correctness = report["correctness"]

    print("ZabanLab Persian NLP evaluation")
    print(f"Pipeline version: {report['pipelineVersion']}")
    print(f"Corpus version:   {report['corpusVersion']}")
    print(f"Cases:            {report['caseCount']}")
    print(f"Processing OK:    {processing['successRate']['matched']}/{processing['successRate']['total']} "
          f"(rate {_format_rate(processing['successRate']['rate'])})")
    print(f"Normalization:    {correctness['normalizationExactMatchRate']['matched']}/"
          f"{correctness['normalizationExactMatchRate']['total']} "
          f"(rate {_format_rate(correctness['normalizationExactMatchRate']['rate'])})")
    print(f"Tokenization:     {correctness['tokenizationExactMatchRate']['matched']}/"
          f"{correctness['tokenizationExactMatchRate']['total']} "
          f"(rate {_format_rate(correctness['tokenizationExactMatchRate']['rate'])})")
    print("Integrity:")
    for name, rate in report["integrity"].items():
        print(f"  {name}: {rate['matched']}/{rate['total']} "
              f"(rate {_format_rate(rate['rate'])})")
    latency = report["performance"]["latencyMs"]
    print(
        "Corpus latency ms: "
        f"count={latency['count']} average={latency['averageMs']} "
        f"median={latency['medianMs']} p95={latency['p95Ms']}"
    )
    print("Benchmark latency ms:")
    for name, result in report["benchmark"]["cases"].items():
        print(
            f"  {name}: chars={result['characters']} count={result['count']} "
            f"average={result['averageMs']} median={result['medianMs']} "
            f"p95={result['p95Ms']} failures={result['failures']}"
        )
    if report["failures"]:
        print("Failures:")
        for failure in report["failures"]:
            print(f"  {failure['caseId']}: {failure['error']}")
    if output_path is not None:
        print(f"JSON report: {output_path}")


def _format_rate(rate: float | None) -> str:
    return "n/a" if rate is None else f"{rate:.4f}"


def parse_arguments(argv: list[str] | None = None) -> argparse.Namespace:
    parser = argparse.ArgumentParser(description="Run the ZabanLab Persian NLP evaluation.")
    parser.add_argument(
        "--corpus",
        type=Path,
        default=SERVICE_ROOT / "evaluation" / "corpus" / "fa_eval_corpus_v1.json",
        help="Path to the versioned evaluation corpus JSON file.",
    )
    parser.add_argument(
        "--output",
        type=Path,
        default=SERVICE_ROOT / "evaluation" / "results" / "evaluation_result.json",
        help="Path for the machine-readable JSON report.",
    )
    parser.add_argument(
        "--benchmark-iterations",
        type=int,
        default=5,
        help="Iterations per benchmark input (default: 5).",
    )
    parser.add_argument(
        "--minimum-normalization-rate",
        type=float,
        default=1.0,
        help="Minimum accepted normalization exact-match rate (default: 1.0).",
    )
    parser.add_argument(
        "--minimum-tokenization-rate",
        type=float,
        default=1.0,
        help="Minimum accepted tokenization exact-match rate (default: 1.0).",
    )
    return parser.parse_args(argv)


def main(argv: list[str] | None = None) -> int:
    arguments = parse_arguments(argv)

    try:
        corpus = load_corpus(arguments.corpus)
    except CorpusError as exception:
        print(f"Evaluation corpus error: {exception}", file=sys.stderr)
        return 2

    pipeline = PersianNlpPipeline()
    report = build_report(corpus, pipeline, arguments.benchmark_iterations)
    problems = acceptance_failures(
        report,
        minimum_normalization_rate=arguments.minimum_normalization_rate,
        minimum_tokenization_rate=arguments.minimum_tokenization_rate,
    )
    report["acceptance"] = {
        "passed": not problems,
        "problems": problems,
    }

    output_path: Path | None = arguments.output
    if output_path is not None:
        output_path.parent.mkdir(parents=True, exist_ok=True)
        output_path.write_text(
            json.dumps(report, ensure_ascii=False, indent=2) + "\n",
            encoding="utf-8",
        )

    print_summary(report, output_path)

    if problems:
        print("Acceptance failed:")
        for problem in problems:
            print(f"  - {problem}")
        return 1

    print("Acceptance: PASSED")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
