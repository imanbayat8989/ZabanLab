"""Text statistics models with explicit metric names."""

from __future__ import annotations

from pydantic import BaseModel, ConfigDict, Field


class TopWord(BaseModel):
    model_config = ConfigDict(extra="forbid", frozen=True)

    text: str
    count: int


class TextStatistics(BaseModel):
    model_config = ConfigDict(extra="forbid", frozen=True)

    rawCharacterCount: int
    rawCharacterCountWithoutWhitespace: int
    rawUtf8ByteCount: int
    normalizedCharacterCount: int
    normalizedCharacterCountWithoutWhitespace: int
    normalizedUtf8ByteCount: int
    lineCount: int
    sentenceCount: int
    tokenCount: int
    wordTokenCount: int
    uniqueTokenCount: int
    uniqueWordCount: int
    averageWordLength: float | None
    punctuationTokenCount: int
    numberTokenCount: int
    urlTokenCount: int
    emailTokenCount: int
    mentionTokenCount: int
    hashtagTokenCount: int
    emojiTokenCount: int
    symbolTokenCount: int
    zwnjCount: int
    digitCount: int
    topWords: list[TopWord] = Field(default_factory=list)
