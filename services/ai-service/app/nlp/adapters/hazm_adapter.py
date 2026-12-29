"""Isolated Hazm tokenizer adapter.

Only this module imports Hazm. The tokenizer is created lazily on first use so
metadata/version reporting does not load resources.
"""

from __future__ import annotations

from importlib.metadata import version as package_version

from hazm import WordTokenizer

from app.nlp.version import TOKENIZER_ADAPTER_VERSION, TOKENIZER_IMPLEMENTATION


class HazmWordTokenizerAdapter:
    implementation = TOKENIZER_IMPLEMENTATION
    adapter_version = TOKENIZER_ADAPTER_VERSION

    def __init__(self) -> None:
        self._version = package_version("hazm")
        self._tokenizer: WordTokenizer | None = None

    @property
    def version(self) -> str:
        return self._version

    def _get_tokenizer(self) -> WordTokenizer:
        if self._tokenizer is None:
            self._tokenizer = WordTokenizer()

        return self._tokenizer

    def tokenize(self, text: str) -> list[str]:
        if not text or not text.strip():
            return []

        return [str(token) for token in self._get_tokenizer().tokenize(text)]
