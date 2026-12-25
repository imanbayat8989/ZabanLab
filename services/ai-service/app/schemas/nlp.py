"""Pydantic request and response schemas for Phase 5.2 NLP routes."""

from __future__ import annotations

from pydantic import BaseModel, ConfigDict, Field

from app.nlp.config import AppliedConfiguration, NormalizationOptions
from app.nlp.models.statistics import TextStatistics
from app.nlp.models.token import Token


class TextRequest(BaseModel):
    model_config = ConfigDict(extra="forbid")

    text: str = Field(description="UTF-8 input text. Empty or whitespace-only text is rejected.")
    options: NormalizationOptions = Field(
        default_factory=NormalizationOptions,
        description="Optional normalization and preprocessing switches. All destructive switches default to off.",
    )


class StatisticsRequest(TextRequest):
    includeTopWords: bool = Field(
        default=False,
        description="Include the most frequent word tokens in statistics.topWords.",
    )
    topWordsLimit: int = Field(
        default=20,
        ge=1,
        le=100,
        description="Maximum number of top words to return when includeTopWords is true.",
    )


class BaseNlpResponse(BaseModel):
    model_config = ConfigDict(extra="forbid")

    originalText: str
    normalizedText: str
    pipelineVersion: str
    serviceVersion: str
    configurationHash: str
    appliedSteps: list[str]
    appliedConfiguration: AppliedConfiguration


class NormalizeResponse(BaseNlpResponse):
    pass


class TokenizeResponse(BaseNlpResponse):
    tokens: list[Token]


class StatisticsResponse(BaseNlpResponse):
    statistics: TextStatistics


class ProcessResponse(BaseNlpResponse):
    tokens: list[Token]
    statistics: TextStatistics
