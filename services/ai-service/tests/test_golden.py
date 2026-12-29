from __future__ import annotations

import json
from pathlib import Path

import pytest

from app.nlp.config import NormalizationOptions
from app.nlp.pipeline import PersianNlpPipeline
from app.nlp.version import PIPELINE_VERSION

FIXTURES_DIR = Path(__file__).resolve().parents[1] / "fixtures"


def _load_fixture(name: str) -> dict:
    return json.loads((FIXTURES_DIR / name).read_text(encoding="utf-8"))


NORMALIZATION_FIXTURE = _load_fixture("golden_normalization.json")
TOKENIZATION_FIXTURE = _load_fixture("golden_tokenization.json")


@pytest.fixture(scope="module")
def pipeline() -> PersianNlpPipeline:
    return PersianNlpPipeline()


def test_golden_fixture_versions_match_pipeline() -> None:
    assert NORMALIZATION_FIXTURE["pipelineVersion"] == PIPELINE_VERSION
    assert TOKENIZATION_FIXTURE["pipelineVersion"] == PIPELINE_VERSION
    assert len(NORMALIZATION_FIXTURE["cases"]) >= 10
    assert len(TOKENIZATION_FIXTURE["cases"]) >= 5


@pytest.mark.parametrize(
    "case",
    NORMALIZATION_FIXTURE["cases"],
    ids=lambda case: case["name"],
)
def test_golden_normalization(
    pipeline: PersianNlpPipeline,
    case: dict,
) -> None:
    options = NormalizationOptions(**case["options"])

    result = pipeline.normalize(case["text"], options)

    assert result.originalText == case["text"]
    assert result.normalizedText == case["expectedNormalized"]
    assert result.appliedSteps == case["expectedAppliedSteps"]
    assert result.pipelineVersion == PIPELINE_VERSION


@pytest.mark.parametrize(
    "case",
    TOKENIZATION_FIXTURE["cases"],
    ids=lambda case: case["name"],
)
def test_golden_tokenization(
    pipeline: PersianNlpPipeline,
    case: dict,
) -> None:
    result = pipeline.tokenize(case["text"], NormalizationOptions())

    assert [token.model_dump(mode="json") for token in result.tokens] == case["expectedTokens"]
    for token in result.tokens:
        assert result.normalizedText[token.start : token.end] == token.text
