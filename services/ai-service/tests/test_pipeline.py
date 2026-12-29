from __future__ import annotations

import re

import pytest

from app.nlp.config import DigitPolicy, NormalizationOptions, WhitespaceMode
from app.nlp.pipeline import PersianNlpPipeline
from app.nlp.version import PIPELINE_VERSION


@pytest.fixture(scope="module")
def pipeline() -> PersianNlpPipeline:
    return PersianNlpPipeline()


def test_pipeline_version_is_explicit_and_ready(pipeline: PersianNlpPipeline) -> None:
    assert pipeline.pipeline_version == PIPELINE_VERSION == "persian_standard-1.0.0"
    assert pipeline.is_ready() is True


def test_process_returns_unified_result_with_applied_configuration(
    pipeline: PersianNlpPipeline,
) -> None:
    text = "  كتاب هاي من ۱۲۳ نفر هستند و مي\u200cروند به خانه.  "
    result = pipeline.process(text, NormalizationOptions())

    assert result.originalText == text
    assert result.normalizedText == "کتاب های من ۱۲۳ نفر هستند و می\u200cروند به خانه."
    assert result.pipelineVersion == PIPELINE_VERSION
    assert re.fullmatch(r"[0-9a-f]{64}", result.configurationHash)
    assert result.appliedSteps == ["unicode_nfc", "arabic_yeh_kaf_map", "whitespace_collapse"]
    assert result.appliedConfiguration.normalization == NormalizationOptions()
    assert result.appliedConfiguration.tokenizer.implementation == "hazm"
    assert result.appliedConfiguration.tokenizer.version == "0.12.1"
    assert result.appliedConfiguration.tokenizer.adapterVersion == "1"
    assert result.tokens
    assert all(token.index == index for index, token in enumerate(result.tokens))
    assert result.statistics.tokenCount == len(result.tokens)
    assert result.statistics.wordTokenCount == sum(
        token.type.value == "word" for token in result.tokens
    )


def test_individual_pipeline_methods_agree(pipeline: PersianNlpPipeline) -> None:
    text = "  كتاب هاي من ۱۲۳ نفر هستند و مي\u200cروند به خانه.  "
    options = NormalizationOptions()
    process_result = pipeline.process(text, options)
    tokenize_result = pipeline.tokenize(text, options)
    statistics_result = pipeline.statistics(text, options)
    normalize_result = pipeline.normalize(text, options)

    assert process_result.normalizedText == tokenize_result.normalizedText
    assert process_result.normalizedText == statistics_result.normalizedText
    assert process_result.normalizedText == normalize_result.normalizedText
    assert process_result.tokens == tokenize_result.tokens
    assert process_result.statistics == statistics_result.statistics
    assert process_result.configurationHash == tokenize_result.configurationHash
    assert process_result.configurationHash == statistics_result.configurationHash
    assert process_result.configurationHash == normalize_result.configurationHash


def test_normalize_applies_stop_word_option_consistently(pipeline: PersianNlpPipeline) -> None:
    text = "من به خانه رفتم و کتاب خواندم."
    options = NormalizationOptions(removeStopWords=True)
    normalize_result = pipeline.normalize(text, options)
    process_result = pipeline.process(text, options)

    assert normalize_result.normalizedText == "خانه رفتم کتاب خواندم."
    assert normalize_result.normalizedText == process_result.normalizedText
    assert "stop_words_removed" in normalize_result.appliedSteps
    assert normalize_result.originalText == text


def test_same_input_and_config_produce_deterministic_results(pipeline: PersianNlpPipeline) -> None:
    text = "  سلام، دنیا! Python و Finglish با ۱۲۳ و 😊  "
    options = NormalizationOptions(
        digitPolicy=DigitPolicy.latin,
        removePunctuation=True,
        lowercaseEnglish=True,
    )

    first = pipeline.process(text, options)
    second = pipeline.process(text, options)
    other_instance = PersianNlpPipeline().process(text, options)

    assert first.model_dump(mode="json") == second.model_dump(mode="json")
    assert first.model_dump(mode="json") == other_instance.model_dump(mode="json")


def test_configuration_hash_changes_with_pipeline_options_and_stays_stable(
    pipeline: PersianNlpPipeline,
) -> None:
    text = "سلام ۱۲۳ Python، دنیا!"
    default_hash = pipeline.normalize(text, NormalizationOptions()).configurationHash

    variants = [
        NormalizationOptions(whitespaceMode=WhitespaceMode.preserve),
        NormalizationOptions(digitPolicy=DigitPolicy.persian),
        NormalizationOptions(removeDiacritics=True),
        NormalizationOptions(removeTatweel=True),
        NormalizationOptions(removePunctuation=True),
        NormalizationOptions(removeStopWords=True),
        NormalizationOptions(lowercaseEnglish=True),
    ]

    hashes = {default_hash}
    for options in variants:
        current = pipeline.normalize(text, options).configurationHash
        assert re.fullmatch(r"[0-9a-f]{64}", current)
        assert current not in hashes
        assert current == pipeline.tokenize(text, options).configurationHash
        hashes.add(current)


def test_every_destructive_option_is_off_by_default(pipeline: PersianNlpPipeline) -> None:
    text = "مُحَمَّد كــتاب ۱۲۳، Python و Finglish."
    result = pipeline.process(text, NormalizationOptions())
    config = result.appliedConfiguration.normalization

    assert config.digitPolicy == DigitPolicy.preserve
    assert config.whitespaceMode == WhitespaceMode.collapse
    assert all(
        getattr(config, field) is False
        for field in (
            "removeDiacritics",
            "removeTatweel",
            "removePunctuation",
            "removeStopWords",
            "lowercaseEnglish",
        )
    )
    assert result.normalizedText == "مُحَمَّد کــتاب ۱۲۳، Python و Finglish."


def test_mixed_persian_english_options_compose(pipeline: PersianNlpPipeline) -> None:
    text = "  كتاب هاي من ۱۲۳ نفر هستند و Python می\u200cنویسند.  "
    options = NormalizationOptions(
        removeStopWords=True,
        digitPolicy=DigitPolicy.latin,
        removePunctuation=True,
    )

    result = pipeline.process(text, options)

    assert result.originalText == text
    assert result.normalizedText == "کتاب های 123 نفر هستند Python می\u200cنویسند"
    assert "من" not in [token.text for token in result.tokens]
    assert "و" not in [token.text for token in result.tokens]
    assert all(token.type.value != "punctuation" for token in result.tokens)
    assert result.statistics.numberTokenCount == 1
    assert result.statistics.punctuationTokenCount == 0
    assert result.statistics.zwnjCount == 1
