"""Tokenizer adapter interfaces.

NLP code depends on these protocols, not on Hazm directly.
"""

from __future__ import annotations

from typing import Protocol


class WordTokenizerAdapter(Protocol):
    @property
    def implementation(self) -> str: ...

    @property
    def version(self) -> str: ...

    @property
    def adapter_version(self) -> str: ...

    def tokenize(self, text: str) -> list[str]: ...
