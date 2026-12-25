"""Persian-aware tokenization with an isolated Hazm adapter.

Special tokens (URLs, emails, mentions, hashtags, emojis) are found before the
Hazm word tokenizer. Hazm does not keep URLs/emails together and attaches
adjacent emojis to words on its own, so the wrapper shields those spans and
returns predictable single tokens with Unicode code-point offsets.
"""

from __future__ import annotations

import re
import unicodedata
from dataclasses import dataclass
from typing import Iterable

from app.nlp.adapters.base import WordTokenizerAdapter
from app.nlp.adapters.hazm_adapter import HazmWordTokenizerAdapter
from app.nlp.config import TokenizerMetadata
from app.nlp.models.token import Token, TokenType
from app.nlp.normalizer import ZWNJ, is_punctuation

_URL_PATTERN = re.compile(
    r"(?:https?://|www\.)[A-Za-z0-9\-._~:/?#\[\]@!$&'()*+,;=%]+",
    re.IGNORECASE,
)
_EMAIL_PATTERN = re.compile(
    r"[A-Za-z0-9._%+\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,}"
)
_MENTION_PATTERN = re.compile(r"@[A-Za-z0-9_]+")
_HASHTAG_PATTERN = re.compile(r"#[A-Za-z0-9_\u0600-\u06FF\u200C]+")

_EMOJI_CLASS = (
    "\U0001F000-\U0001FAFF"
    "\U00002600-\U000027BF"
    "\U00002B00-\U00002BFF"
    "\U00002300-\U000023FF"
)
_EMOJI_PATTERN = re.compile(
    f"(?:[{_EMOJI_CLASS}](?:[\uFE0F\U0001F3FB-\U0001F3FF])?"
    f"(?:\u200D[{_EMOJI_CLASS}](?:[\uFE0F\U0001F3FB-\U0001F3FF])?)*)+"
)

_SPECIAL_PATTERNS = (
    (TokenType.url, _URL_PATTERN),
    (TokenType.email, _EMAIL_PATTERN),
    (TokenType.mention, _MENTION_PATTERN),
    (TokenType.hashtag, _HASHTAG_PATTERN),
    (TokenType.emoji, _EMOJI_PATTERN),
)
_URL_TRAILING_PUNCTUATION = ".,!?;:،؛؟"
_SENTENCE_TERMINATORS = frozenset({".", "!", "?", "؟", "۔", "…"})
_NUMBER_SEPARATORS = frozenset(".,٬٫/-:")


@dataclass(frozen=True)
class _SpecialSpan:
    start: int
    end: int
    token_type: TokenType


def _match_special(text: str, position: int) -> _SpecialSpan | None:
    character = text[position]

    for token_type, pattern in _SPECIAL_PATTERNS:
        if token_type == TokenType.url:
            if not text[position : position + 8].lower().startswith(
                ("http://", "https://", "www.")
            ):
                continue
        elif token_type == TokenType.email:
            if not (character.isascii() and (character.isalnum() or character in "._%+-")):
                continue
        elif token_type == TokenType.mention:
            if character != "@":
                continue
        elif token_type == TokenType.hashtag:
            if character != "#":
                continue
        elif token_type == TokenType.emoji:
            if ord(character) not in _emoji_codepoints():
                continue

        match = pattern.match(text, position)

        if not match:
            continue

        end = match.end()

        if token_type == TokenType.url:
            trimmed = match.group(0).rstrip(_URL_TRAILING_PUNCTUATION)
            end = position + len(trimmed)

        if end > position:
            return _SpecialSpan(start=position, end=end, token_type=token_type)

    return None


def _emoji_codepoints() -> set[int]:
    global _EMOJI_CODEPOINT_SET

    if not _EMOJI_CODEPOINT_SET:
        ranges = (
            (0x1F000, 0x1FAFF),
            (0x2600, 0x27BF),
            (0x2B00, 0x2BFF),
            (0x2300, 0x23FF),
        )
        for start, end in ranges:
            _EMOJI_CODEPOINT_SET.update(range(start, end + 1))

    return _EMOJI_CODEPOINT_SET


_EMOJI_CODEPOINT_SET: set[int] = set()


def _find_special_spans(text: str) -> list[_SpecialSpan]:
    spans: list[_SpecialSpan] = []
    position = 0
    length = len(text)

    while position < length:
        span = _match_special(text, position)

        if span is not None:
            spans.append(span)
            position = span.end
        else:
            position += 1

    return spans


def _segments(text: str) -> Iterable[tuple[int, int, TokenType | None]]:
    """Yield gap and special segments in order: (start, end, token_type)."""

    cursor = 0

    for span in _find_special_spans(text):
        if cursor < span.start:
            yield cursor, span.start, None
        yield span.start, span.end, span.token_type
        cursor = span.end

    if cursor < len(text):
        yield cursor, len(text), None


def _looks_like_number(text: str) -> bool:
    return any(ch.isdecimal() for ch in text) and all(
        ch.isdecimal() or ch in _NUMBER_SEPARATORS for ch in text
    )


def classify_token(text: str) -> TokenType:
    if not text:
        return TokenType.symbol

    if all(is_punctuation(ch) for ch in text):
        return TokenType.punctuation

    if _looks_like_number(text):
        return TokenType.number

    if any(ch.isalpha() for ch in text):
        return TokenType.word

    return TokenType.symbol


class PersianTokenizer:
    """Predictable Persian tokenizer with offsets in Unicode code points."""

    def __init__(self, adapter: WordTokenizerAdapter | None = None) -> None:
        self._adapter = adapter or HazmWordTokenizerAdapter()

    @property
    def metadata(self) -> TokenizerMetadata:
        return TokenizerMetadata(
            implementation=self._adapter.implementation,
            version=self._adapter.version,
            adapterVersion=self._adapter.adapter_version,
        )

    def tokenize(self, text: str) -> list[Token]:
        tokens: list[Token] = []

        for start, end, token_type in _segments(text):
            segment = text[start:end]

            if token_type is not None:
                tokens.append(
                    Token(
                        index=len(tokens),
                        text=segment,
                        type=token_type,
                        start=start,
                        end=end,
                    )
                )
                continue

            if not segment.strip():
                continue

            for relative_start, relative_end, token_text in self._tokenize_gap(segment):
                absolute_start = start + relative_start
                absolute_end = start + relative_end
                exact_text = text[absolute_start:absolute_end]

                tokens.append(
                    Token(
                        index=len(tokens),
                        text=exact_text if exact_text else token_text,
                        type=classify_token(exact_text if exact_text else token_text),
                        start=absolute_start,
                        end=absolute_end,
                    )
                )

        return tokens

    def _tokenize_gap(self, gap: str) -> list[tuple[int, int, str]]:
        hazm_tokens = self._adapter.tokenize(gap)
        located = self._locate_tokens(gap, hazm_tokens)

        if located is not None:
            return located

        return self._fallback_tokenize(gap)

    @staticmethod
    def _locate_tokens(
        gap: str,
        tokens: list[str],
    ) -> list[tuple[int, int, str]] | None:
        located: list[tuple[int, int, str]] = []
        cursor = 0

        for token in tokens:
            if not token:
                continue

            position = gap.find(token, cursor)

            if position == -1 or gap[cursor:position].strip():
                return None

            located.append((position, position + len(token), token))
            cursor = position + len(token)

        if gap[cursor:].strip():
            return None

        return located

    @staticmethod
    def _fallback_tokenize(gap: str) -> list[tuple[int, int, str]]:
        tokens: list[tuple[int, int, str]] = []
        position = 0
        length = len(gap)

        while position < length:
            character = gap[position]

            if character.isspace():
                position += 1
                continue

            start = position

            if is_punctuation(character):
                position += 1
                while position < length and is_punctuation(gap[position]):
                    position += 1
            elif character.isdecimal():
                position += 1
                while position < length and (
                    gap[position].isdecimal()
                    or (
                        gap[position] in _NUMBER_SEPARATORS
                        and position + 1 < length
                        and gap[position + 1].isdecimal()
                    )
                ):
                    position += 1
            elif (
                character.isalpha()
                or character == ZWNJ
                or character == "_"
                or unicodedata.category(character).startswith("M")
            ):
                position += 1
                while position < length and (
                    gap[position].isalpha()
                    or gap[position].isdecimal()
                    or gap[position] in {ZWNJ, "_"}
                    or unicodedata.category(gap[position]).startswith("M")
                ):
                    position += 1
            else:
                position += 1

            tokens.append((start, position, gap[start:position]))

        return tokens


def split_sentences(text: str) -> list[str]:
    """Split normalized text into non-empty heuristic sentences.

    Boundaries are sentence terminators or newlines. Terminators inside URLs,
    emails, mentions and hashtags are ignored. A dot between digits is not a
    boundary, so decimal numbers such as 3.14 stay in one sentence. Runs of
    terminators (for example ``...``) count as one boundary.
    """

    if not text:
        return []

    special_spans = _find_special_spans(text)
    span_index = 0
    sentences: list[str] = []
    start = 0
    position = 0
    length = len(text)

    while position < length:
        while span_index < len(special_spans) and special_spans[span_index].end <= position:
            span_index += 1

        if span_index < len(special_spans):
            span = special_spans[span_index]
            if span.start <= position < span.end:
                position = span.end
                continue

        character = text[position]

        if character == "\n":
            segment = text[start:position].strip()
            if segment:
                sentences.append(segment)
            start = position + 1
            position += 1
            continue

        if character in _SENTENCE_TERMINATORS:
            if (
                character == "."
                and position > 0
                and position + 1 < length
                and text[position - 1].isdecimal()
                and text[position + 1].isdecimal()
            ):
                position += 1
                continue

            boundary = position + 1
            while boundary < length and text[boundary] in _SENTENCE_TERMINATORS:
                boundary += 1

            segment = text[start:boundary].strip()
            if segment:
                sentences.append(segment)

            start = boundary
            position = boundary
            continue

        position += 1

    trailing = text[start:].strip()
    if trailing:
        sentences.append(trailing)

    return sentences
