"""Token model and token types."""

from __future__ import annotations

from enum import Enum

from pydantic import BaseModel, ConfigDict


class TokenType(str, Enum):
    word = "word"
    number = "number"
    punctuation = "punctuation"
    url = "url"
    email = "email"
    mention = "mention"
    hashtag = "hashtag"
    emoji = "emoji"
    symbol = "symbol"


class Token(BaseModel):
    model_config = ConfigDict(extra="forbid", frozen=True)

    index: int
    text: str
    type: TokenType
    start: int
    end: int
