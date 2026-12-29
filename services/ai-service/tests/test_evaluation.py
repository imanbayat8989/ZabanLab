from __future__ import annotations

import copy
import json
from pathlib import Path

from app.nlp.pipeline import PersianNlpPipeline
from evaluation.runner import (
    CorpusError,
    acceptance_failures,
    evaluate_corpus,
    load_corpus,
    validate_corpus,
)

CORPUS_PATH = (
    Path(__file__).resolve().parents[1]
    / "evaluation"
    / "corpus"
    / "fa_eval_corpus_v1.json"
)


def test_corpus_is_valid_and_covers_required_categories() -> None:
    corpus = load_corpus(CORPUS_PATH)

    assert corpus["corpusVersion"] == "1.0.0"
    assert corpus["license"] == "CC0-1.0"
    assert len(corpus["cases"]) >= 12
    assert len({case["id"] for case in corpus["cases"]}) == len(corpus["cases"])
    assert any(case.get("options") for case in corpus["cases"])


def test_corpus_rejects_duplicate_ids() -> None:
    corpus = load_corpus(CORPUS_PATH)
    broken = copy.deepcopy(corpus)
    broken["cases"].append(copy.deepcopy(broken["cases"][0]))

    try:
        validate_corpus(broken)
    except CorpusError as exception:
        assert "Duplicate case id" in str(exception)
    else:
        raise AssertionError("Duplicate ids must be rejected.")


def test_corpus_rejects_malformed_options_and_expectations() -> None:
    corpus = load_corpus(CORPUS_PATH)

    mutations = [
        lambda broken: broken["cases"][0].__setitem__("options", {"bad": True}),
        lambda broken: broken["cases"][0].__setitem__("options", "bad"),
        lambda broken: broken["cases"][0].__setitem__("expectedPreservedTokens", "oops"),
        lambda broken: broken["cases"][0].__setitem__("expectedDigitCount", True),
        lambda broken: broken["cases"][0].__setitem__("expectedNormalized", 123),
    ]

    for mutate in mutations:
        broken = copy.deepcopy(corpus)
        mutate(broken)
        try:
            validate_corpus(broken)
        except CorpusError:
            pass
        else:
            raise AssertionError("Malformed corpus data must be rejected.")


def test_runner_returns_corpus_error_exit_code(tmp_path: Path) -> None:
    corpus_path = tmp_path / "invalid-corpus.json"
    corpus_path.write_text("{}", encoding="utf-8")

    from evaluation.runner import main

    exit_code = main(
        [
            "--corpus",
            str(corpus_path),
            "--output",
            str(tmp_path / "result.json"),
        ]
    )

    assert exit_code == 2
    assert not (tmp_path / "result.json").exists()


def test_evaluation_runner_metrics_match_current_pipeline() -> None:
    corpus = load_corpus(CORPUS_PATH)
    report = evaluate_corpus(corpus, PersianNlpPipeline())

    assert report["processing"]["failureCount"] == 0
    assert report["processing"]["successRate"]["rate"] == 1.0
    assert report["correctness"]["normalizationExactMatchRate"]["rate"] == 1.0
    assert report["correctness"]["tokenizationExactMatchRate"]["rate"] == 1.0

    for name, rate in report["integrity"].items():
        assert rate["total"] > 0, name
        assert rate["rate"] == 1.0, name

    assert report["performance"]["latencyMs"]["count"] == len(corpus["cases"])
    assert report["performance"]["latencyMs"]["medianMs"] is not None

    report["benchmark"] = {"cases": {}}
    assert acceptance_failures(
        report,
        minimum_normalization_rate=1.0,
        minimum_tokenization_rate=1.0,
    ) == []


def test_acceptance_fails_when_verified_expectation_mismatches() -> None:
    corpus = load_corpus(CORPUS_PATH)
    broken = copy.deepcopy(corpus)
    broken["cases"][0]["expectedNormalized"] = "متن اشتباه"
    report = evaluate_corpus(broken, PersianNlpPipeline())
    report["benchmark"] = {"cases": {}}

    assert report["correctness"]["normalizationExactMatchRate"]["rate"] < 1.0
    problems = acceptance_failures(
        report,
        minimum_normalization_rate=1.0,
        minimum_tokenization_rate=1.0,
    )
    assert any("Normalization exact-match rate" in problem for problem in problems)


def test_runner_writes_json_report_and_returns_zero(tmp_path: Path) -> None:
    output = tmp_path / "result.json"

    from evaluation.runner import main

    exit_code = main(
        [
            "--corpus",
            str(CORPUS_PATH),
            "--output",
            str(output),
            "--benchmark-iterations",
            "1",
        ]
    )

    assert exit_code == 0
    report = json.loads(output.read_text(encoding="utf-8"))
    assert report["acceptance"]["passed"] is True
    assert report["pipelineVersion"] == "persian_standard-1.0.0"
    assert report["corpusVersion"] == "1.0.0"
    assert report["runtime"]["pythonVersion"]
    assert report["benchmark"]["cases"]["large_persian"]["characters"] <= 100000
