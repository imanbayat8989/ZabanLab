from __future__ import annotations

import pytest

from app.nlp.config import DigitPolicy, NormalizationOptions, WhitespaceMode
from app.nlp.normalizer import Normalizer, ZWNJ

DEFAULT_STEPS = ("unicode_nfc", "arabic_yeh_kaf_map", "whitespace_collapse")


def normalize(text: str, **options: object):
    return Normalizer().normalize(text, NormalizationOptions(**options))


def test_default_options_follow_approved_policy() -> None:
    options = NormalizationOptions()

    assert options.whitespaceMode == WhitespaceMode.collapse
    assert options.digitPolicy == DigitPolicy.preserve
    assert options.removeDiacritics is False
    assert options.removeTatweel is False
    assert options.removePunctuation is False
    assert options.removeStopWords is False
    assert options.lowercaseEnglish is False


def test_default_applied_steps_and_original_unchanged() -> None:
    text = "  كتاب هاي من ۱۲۳ نفر هستند و مي\u200cروند به خانه.  "
    result = normalize(text)

    assert text == "  كتاب هاي من ۱۲۳ نفر هستند و مي\u200cروند به خانه.  "
    assert result.text == "کتاب های من ۱۲۳ نفر هستند و می\u200cروند به خانه."
    assert result.appliedSteps == DEFAULT_STEPS


def test_arabic_yeh_and_kaf_map_to_persian() -> None:
    result = normalize("كتاب يادگيري")

    assert result.text == "کتاب یادگیری"
    assert result.appliedSteps == DEFAULT_STEPS


@pytest.mark.parametrize("character", ["ة", "أ", "إ", "ؤ", "ئ", "ٱ", "ۀ", "ە"])
def test_other_arabic_letters_stay_unchanged(character: str) -> None:
    assert normalize(character).text == character


def test_zwnj_is_preserved_by_default() -> None:
    text = "نمی\u200cدانم و خانه\u200cها"

    result = normalize(text)

    assert result.text == text
    assert result.text.count(ZWNJ) == 2


@pytest.mark.parametrize(
    "text",
    [
        "۱۲۳ ٤٥٦ 789",
        "مُحَمَّد",
        "کــتاب",
        "سلام، دنیا! (تست)؟",
        "من به خانه رفتم و کتاب خواندم.",
    ],
)
def test_default_preserves_digits_diacritics_tatweel_punctuation_and_stop_words(
    text: str,
) -> None:
    assert normalize(text).text == text


def test_default_preserves_urls_emails_emojis_and_mixed_english() -> None:
    text = "من Python و Finglish می‌نویسم: ali@example.com https://example.org/a?x=1 😊"

    assert normalize(text).text == text


def test_whitespace_collapses_tabs_crlf_and_trims() -> None:
    result = normalize("  خط اول  \r\n\r\n  خط\t\tدوم  \n\n")

    assert result.text == "خط اول\n\nخط دوم"
    assert result.appliedSteps == DEFAULT_STEPS


def test_whitespace_preserve_keeps_internal_spacing_but_trims_and_fixes_line_endings() -> None:
    result = normalize(
        "  خط اول  \r\n\r\n  خط\t\tدوم  ",
        whitespaceMode=WhitespaceMode.preserve,
    )

    assert result.text == "خط اول  \n\n  خط\t\tدوم"
    assert result.appliedSteps == ("unicode_nfc", "arabic_yeh_kaf_map", "whitespace_preserve")


def test_empty_and_whitespace_only_inputs_normalize_to_empty() -> None:
    assert normalize("").text == ""
    assert normalize("   \t\n  ").text == ""


def test_nfc_composition_is_applied() -> None:
    result = normalize("ا\u0653")

    assert result.text == "آ"


@pytest.mark.parametrize(
    ("policy", "text", "expected"),
    [
        (DigitPolicy.latin, "۱۲۳ ٤٥٦ 789", "123 456 789"),
        (DigitPolicy.persian, "123 ٤٥٦ 789", "۱۲۳ ۴۵۶ ۷۸۹"),
        (DigitPolicy.arabic, "123 ۱۲۳ ٤٥٦", "١٢٣ ١٢٣ ٤٥٦"),
    ],
)
def test_digit_policies_convert_digits(
    policy: DigitPolicy,
    text: str,
    expected: str,
) -> None:
    result = normalize(text, digitPolicy=policy)

    assert result.text == expected
    assert result.appliedSteps == (
        "unicode_nfc",
        "arabic_yeh_kaf_map",
        f"digits_{policy.value}",
        "whitespace_collapse",
    )


def test_remove_diacritics_is_independent_from_tatweel() -> None:
    result = normalize("مُحَمَّد كــتاب", removeDiacritics=True)

    assert result.text == "محمد کــتاب"
    assert result.appliedSteps == (
        "unicode_nfc",
        "arabic_yeh_kaf_map",
        "diacritics_removed",
        "whitespace_collapse",
    )


def test_remove_tatweel_is_independent_from_diacritics() -> None:
    result = normalize("مُحَمَّد كــتاب", removeTatweel=True)

    assert result.text == "مُحَمَّد کتاب"
    assert result.appliedSteps == (
        "unicode_nfc",
        "arabic_yeh_kaf_map",
        "tatweel_removed",
        "whitespace_collapse",
    )


def test_remove_punctuation_is_opt_in_and_preserves_zwnj_and_emoji() -> None:
    result = normalize("سلام، دنیا! (خانه\u200cها) 🙂", removePunctuation=True)

    assert result.text == "سلام دنیا خانه\u200cها 🙂"
    assert result.appliedSteps == (
        "unicode_nfc",
        "arabic_yeh_kaf_map",
        "punctuation_removed",
        "whitespace_collapse",
    )
    assert normalize("سلام، دنیا!").text == "سلام، دنیا!"


def test_lowercase_english_is_opt_in_and_keeps_other_characters() -> None:
    source = "Python و Finglish و URL123، ۱۲۳!"

    result = normalize(source, lowercaseEnglish=True)

    assert result.text == "python و finglish و url123، ۱۲۳!"
    assert result.appliedSteps == (
        "unicode_nfc",
        "arabic_yeh_kaf_map",
        "english_lowercased",
        "whitespace_collapse",
    )
    assert normalize(source).text == source


def test_all_options_are_independent_and_steps_are_ordered() -> None:
    result = normalize(
        "  مُحَمَّد كــتاب ۱۲۳، Python!  ",
        digitPolicy=DigitPolicy.latin,
        removeDiacritics=True,
        removeTatweel=True,
        removePunctuation=True,
        lowercaseEnglish=True,
    )

    assert result.text == "محمد کتاب 123 python"
    assert result.appliedSteps == (
        "unicode_nfc",
        "arabic_yeh_kaf_map",
        "diacritics_removed",
        "tatweel_removed",
        "digits_latin",
        "punctuation_removed",
        "english_lowercased",
        "whitespace_collapse",
    )


@pytest.mark.parametrize(
    ("text", "options"),
    [
        ("كتاب هاي من ۱۲۳ نفر هستند و می\u200cروند به خانه.", {}),
        ("مُحَمَّد كــتاب ۱۲۳! Python", {"removeDiacritics": True, "digitPolicy": "latin"}),
        ("سلام، دنیا! (تست) 🙂", {"removePunctuation": True}),
        ("Python و Finglish", {"lowercaseEnglish": True}),
        ("خط اول\r\n\r\n  خط  دوم\t\tاست  ", {}),
    ],
)
def test_normalization_is_idempotent(text: str, options: dict[str, object]) -> None:
    once = normalize(text, **options)
    twice = normalize(once.text, **options)

    assert twice.text == once.text
