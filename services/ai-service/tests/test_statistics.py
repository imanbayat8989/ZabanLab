from __future__ import annotations

import pytest

from app.nlp.config import NormalizationOptions
from app.nlp.pipeline import PersianNlpPipeline


@pytest.fixture(scope="module")
def pipeline() -> PersianNlpPipeline:
    return PersianNlpPipeline()


def test_statistics_for_persian_sentence_with_zwnj_and_punctuation(
    pipeline: PersianNlpPipeline,
) -> None:
    result = pipeline.statistics("می\u200cرود به خانه.", NormalizationOptions())
    statistics = result.statistics

    assert statistics.rawCharacterCount == 15
    assert statistics.rawCharacterCountWithoutWhitespace == 13
    assert statistics.rawUtf8ByteCount == 28
    assert statistics.normalizedCharacterCount == 15
    assert statistics.normalizedCharacterCountWithoutWhitespace == 13
    assert statistics.normalizedUtf8ByteCount == 28
    assert statistics.lineCount == 1
    assert statistics.sentenceCount == 1
    assert statistics.tokenCount == 4
    assert statistics.wordTokenCount == 3
    assert statistics.uniqueTokenCount == 4
    assert statistics.uniqueWordCount == 3
    assert statistics.averageWordLength == 4.0
    assert statistics.punctuationTokenCount == 1
    assert statistics.numberTokenCount == 0
    assert statistics.zwnjCount == 1
    assert statistics.digitCount == 0
    assert statistics.topWords == []


def test_statistics_for_mixed_text_with_url_email_emoji_and_newline(
    pipeline: PersianNlpPipeline,
) -> None:
    text = "سلام!\nایمیل ali@example.com و سایت https://example.org/a?x=1 است 😊"
    result = pipeline.statistics(text, NormalizationOptions())
    statistics = result.statistics

    assert result.normalizedText == text
    assert statistics.rawCharacterCount == 66
    assert statistics.rawCharacterCountWithoutWhitespace == 59
    assert statistics.rawUtf8ByteCount == 86
    assert statistics.normalizedCharacterCount == 66
    assert statistics.normalizedCharacterCountWithoutWhitespace == 59
    assert statistics.normalizedUtf8ByteCount == 86
    assert statistics.lineCount == 2
    assert statistics.sentenceCount == 2
    assert statistics.tokenCount == 9
    assert statistics.wordTokenCount == 5
    assert statistics.uniqueTokenCount == 9
    assert statistics.uniqueWordCount == 5
    assert statistics.averageWordLength == 3.4
    assert statistics.punctuationTokenCount == 1
    assert statistics.numberTokenCount == 0
    assert statistics.urlTokenCount == 1
    assert statistics.emailTokenCount == 1
    assert statistics.mentionTokenCount == 0
    assert statistics.hashtagTokenCount == 0
    assert statistics.emojiTokenCount == 1
    assert statistics.symbolTokenCount == 0
    assert statistics.zwnjCount == 0
    assert statistics.digitCount == 1  # the digit inside the URL


def test_statistics_uses_original_and_normalized_text_separately(
    pipeline: PersianNlpPipeline,
) -> None:
    text = "  كتاب هاي من  "
    result = pipeline.statistics(text, NormalizationOptions())

    assert result.originalText == text
    assert result.normalizedText == "کتاب های من"
    assert result.statistics.rawCharacterCount == 15
    assert result.statistics.normalizedCharacterCount == 11
    assert result.statistics.rawCharacterCountWithoutWhitespace == 9
    assert result.statistics.normalizedCharacterCountWithoutWhitespace == 9


def test_empty_text_statistics_have_zero_counts_and_null_average(
    pipeline: PersianNlpPipeline,
) -> None:
    result = pipeline.statistics("", NormalizationOptions())
    statistics = result.statistics

    assert statistics.rawCharacterCount == 0
    assert statistics.normalizedCharacterCount == 0
    assert statistics.lineCount == 0
    assert statistics.sentenceCount == 0
    assert statistics.tokenCount == 0
    assert statistics.uniqueTokenCount == 0
    assert statistics.uniqueWordCount == 0
    assert statistics.averageWordLength is None


def test_top_words_are_optional_sorted_and_limited(pipeline: PersianNlpPipeline) -> None:
    default_result = pipeline.statistics(
        "کتاب کتاب خانه خانه است",
        NormalizationOptions(),
    )
    assert default_result.statistics.topWords == []

    result = pipeline.statistics(
        "کتاب کتاب خانه خانه است",
        NormalizationOptions(),
        include_top_words=True,
        top_words_limit=2,
    )
    assert [(word.text, word.count) for word in result.statistics.topWords] == [
        ("خانه", 2),
        ("کتاب", 2),
    ]

    limited = pipeline.statistics(
        "کتاب کتاب خانه خانه است",
        NormalizationOptions(),
        include_top_words=True,
        top_words_limit=1,
    )
    assert [(word.text, word.count) for word in limited.statistics.topWords] == [("خانه", 2)]


def test_statistics_reflect_stop_word_removal(pipeline: PersianNlpPipeline) -> None:
    text = "من به خانه رفتم و کتاب خواندم."
    options = NormalizationOptions(removeStopWords=True)
    result = pipeline.process(text, options)

    assert result.normalizedText == "خانه رفتم کتاب خواندم."
    assert result.statistics.tokenCount == 5
    assert result.statistics.wordTokenCount == 4
    assert result.statistics.uniqueWordCount == 4
    assert result.statistics.punctuationTokenCount == 1
    assert result.statistics.averageWordLength == 4.5
    assert result.originalText == text
