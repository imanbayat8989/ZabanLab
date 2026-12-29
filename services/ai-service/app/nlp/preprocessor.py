"""Configurable token-level preprocessing.

Stop-word removal is opt-in. It removes exact tokens from the curated Persian
stop-word list and rebuilds text without those spans. Whitespace around removed
words is normalized so words do not merge.
"""

from __future__ import annotations

from dataclasses import dataclass

from app.nlp.config import WhitespaceMode
from app.nlp.data.stopwords_fa import PERSIAN_STOP_WORDS
from app.nlp.models.token import Token, TokenType
from app.nlp.normalizer import normalize_whitespace


@dataclass(frozen=True)
class StopWordRemovalResult:
    text: str
    removedCount: int


class Preprocessor:
    def remove_stop_words(
        self,
        text: str,
        tokens: list[Token],
    ) -> StopWordRemovalResult:
        spans = [
            (token.start, token.end)
            for token in tokens
            if token.type == TokenType.word and token.text in PERSIAN_STOP_WORDS
        ]

        if not spans:
            return StopWordRemovalResult(text=text, removedCount=0)

        pieces: list[str] = []
        cursor = 0

        for start, end in spans:
            if start < cursor:
                continue

            pieces.append(text[cursor:start])
            cursor = end

        pieces.append(text[cursor:])
        cleaned = normalize_whitespace("".join(pieces), WhitespaceMode.collapse)

        return StopWordRemovalResult(text=cleaned, removedCount=len(spans))
