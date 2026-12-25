"""Deterministic Persian text normalization.

Defaults follow the approved minimally destructive policy:
- NFC normalization.
- Arabic Yeh (U+064A) and Kaf (U+0643) map to Persian Yeh and Kaf.
- ZWNJ, digits, diacritics, Tatweel, punctuation, URLs, emails, emojis and
  English/Finglish text stay untouched by default.
- Whitespace is collapsed and edges are trimmed by default.

Original input is never modified by callers; this module returns a new string.
"""

from __future__ import annotations

import re
import unicodedata
from dataclasses import dataclass

from app.nlp.config import DigitPolicy, NormalizationOptions, WhitespaceMode

ZWNJ = "\u200C"
TATWEEL = "\u0640"
ARABIC_YEH = "\u064A"
PERSIAN_YEH = "\u06CC"
ARABIC_KAF = "\u0643"
PERSIAN_KAF = "\u06A9"

ARABIC_TO_PERSIAN_MAP = str.maketrans(
    {
        ARABIC_YEH: PERSIAN_YEH,
        ARABIC_KAF: PERSIAN_KAF,
    }
)

# Arabic combining marks, harakat and Quranic annotation signs.
DIACRITIC_RANGES = (
    (0x0610, 0x061A),
    (0x064B, 0x065F),
    (0x0670, 0x0670),
    (0x06D6, 0x06ED),
)

LATIN_DIGITS = "".join(chr(ord("0") + index) for index in range(10))
PERSIAN_DIGITS = "".join(chr(0x06F0 + index) for index in range(10))
ARABIC_INDIC_DIGITS = "".join(chr(0x0660 + index) for index in range(10))

_DIGIT_SCRIPTS = (LATIN_DIGITS, PERSIAN_DIGITS, ARABIC_INDIC_DIGITS)
_HORIZONTAL_WHITESPACE = re.compile(r"[ \t\f\v]+")


def _build_digit_translation(target_digits: str) -> dict[int, str]:
    translation: dict[int, str] = {}

    for digits in _DIGIT_SCRIPTS:
        for index, character in enumerate(digits):
            target = target_digits[index]
            if character != target:
                translation[ord(character)] = target

    return translation


_DIGIT_TRANSLATIONS = {
    DigitPolicy.latin: str.maketrans(_build_digit_translation(LATIN_DIGITS)),
    DigitPolicy.persian: str.maketrans(_build_digit_translation(PERSIAN_DIGITS)),
    DigitPolicy.arabic: str.maketrans(_build_digit_translation(ARABIC_INDIC_DIGITS)),
}


@dataclass(frozen=True)
class NormalizedText:
    text: str
    appliedSteps: tuple[str, ...]


def is_diacritic(character: str) -> bool:
    codepoint = ord(character)

    return any(start <= codepoint <= end for start, end in DIACRITIC_RANGES)


def is_punctuation(character: str) -> bool:
    """True for Unicode Punctuation categories (Pc, Pd, Pe, Pf, Pi, Po, Ps)."""

    return unicodedata.category(character).startswith("P")


def normalize_whitespace(value: str, mode: WhitespaceMode) -> str:
    """Normalize line endings and apply the selected whitespace mode."""

    normalized = value.replace("\r\n", "\n").replace("\r", "\n")

    if mode == WhitespaceMode.collapse:
        lines = [
            _HORIZONTAL_WHITESPACE.sub(" ", line).strip(" \t\f\v")
            for line in normalized.split("\n")
        ]
        normalized = "\n".join(lines)

    return normalized.strip()


def _lowercase_ascii_english(value: str) -> str:
    return "".join(character.lower() if "A" <= character <= "Z" else character for character in value)


class Normalizer:
    """Apply deterministic normalization steps without mutating the input."""

    def normalize(self, text: str, options: NormalizationOptions) -> NormalizedText:
        if not isinstance(text, str):
            raise TypeError("text must be a string")

        value = unicodedata.normalize("NFC", text)
        steps = ["unicode_nfc"]

        value = value.translate(ARABIC_TO_PERSIAN_MAP)
        steps.append("arabic_yeh_kaf_map")

        if options.removeDiacritics:
            value = "".join(ch for ch in value if not is_diacritic(ch))
            steps.append("diacritics_removed")

        if options.removeTatweel:
            value = value.replace(TATWEEL, "")
            steps.append("tatweel_removed")

        if options.digitPolicy != DigitPolicy.preserve:
            value = value.translate(_DIGIT_TRANSLATIONS[options.digitPolicy])
            steps.append(f"digits_{options.digitPolicy.value}")

        if options.removePunctuation:
            value = "".join(" " if is_punctuation(ch) else ch for ch in value)
            steps.append("punctuation_removed")

        if options.lowercaseEnglish:
            value = _lowercase_ascii_english(value)
            steps.append("english_lowercased")

        value = normalize_whitespace(value, options.whitespaceMode)
        steps.append(
            "whitespace_collapse"
            if options.whitespaceMode == WhitespaceMode.collapse
            else "whitespace_preserve"
        )

        return NormalizedText(text=value, appliedSteps=tuple(steps))
