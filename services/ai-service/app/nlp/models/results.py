"""Pipeline result models."""

from __future__ import annotations

from pydantic import BaseModel, ConfigDict

from app.nlp.config import AppliedConfiguration
from app.nlp.models.statistics import TextStatistics
from app.nlp.models.token import Token


class NormalizationResult(BaseModel):
    model_config = ConfigDict(extra="forbid", frozen=True)

    originalText: str
    normalizedText: str
    pipelineVersion: str
    configurationHash: str
    appliedSteps: list[str]
    appliedConfiguration: AppliedConfiguration


class TokenizationResult(NormalizationResult):
    tokens: list[Token]


class StatisticsResult(NormalizationResult):
    statistics: TextStatistics


class ProcessResult(NormalizationResult):
    tokens: list[Token]
    statistics: TextStatistics
