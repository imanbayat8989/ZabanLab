from __future__ import annotations

from app.nlp.preprocessor import Preprocessor
from app.nlp.tokenizer import PersianTokenizer


def test_remove_stop_words_removes_exact_curated_words_and_keeps_punctuation() -> None:
    tokenizer = PersianTokenizer()
    preprocessor = Preprocessor()
    text = "من به خانه رفتم و کتاب خواندم."
    original = text
    tokens = tokenizer.tokenize(text)

    result = preprocessor.remove_stop_words(text, tokens)

    assert text == original
    assert result.removedCount == 3
    assert result.text == "خانه رفتم کتاب خواندم."


def test_remove_stop_words_returns_same_text_when_no_word_matches() -> None:
    tokenizer = PersianTokenizer()
    preprocessor = Preprocessor()
    text = "خانه بزرگ و زیباست."
    tokens = tokenizer.tokenize(text)

    result = preprocessor.remove_stop_words(text, tokens)

    assert result.removedCount == 1  # "و"
    assert result.text == "خانه بزرگ زیباست."


def test_remove_stop_words_is_case_and_token_exact_for_english_and_zwnj_words() -> None:
    tokenizer = PersianTokenizer()
    preprocessor = Preprocessor()
    text = "Python and می\u200cرود خانه"
    tokens = tokenizer.tokenize(text)

    result = preprocessor.remove_stop_words(text, tokens)

    assert result.removedCount == 0
    assert result.text == text


def test_remove_stop_words_does_not_remove_substrings_inside_words() -> None:
    tokenizer = PersianTokenizer()
    preprocessor = Preprocessor()
    text = "مردم به منزل من رفتند."
    tokens = tokenizer.tokenize(text)

    result = preprocessor.remove_stop_words(text, tokens)

    assert result.removedCount == 2  # "به" and "من", not substrings of مردم or منزل
    assert result.text == "مردم منزل رفتند."
