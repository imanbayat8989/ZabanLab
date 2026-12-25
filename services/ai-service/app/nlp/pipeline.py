"""Unified Persian NLP pipeline. Pure Python; no FastAPI or HTTP imports."""

from __future__ import annotations

from dataclasses import dataclass

from app.nlp.config import (
    AppliedConfiguration,
    NormalizationOptions,
    compute_configuration_hash,
)
from app.nlp.models.results import (
    NormalizationResult,
    ProcessResult,
    StatisticsResult,
    TokenizationResult,
)
from app.nlp.models.token import Token
from app.nlp.normalizer import Normalizer
from app.nlp.preprocessor import Preprocessor
from app.nlp.statistics import compute_statistics
from app.nlp.tokenizer import PersianTokenizer
from app.nlp.version import PIPELINE_VERSION


@dataclass(frozen=True)
class _PreparedText:
    originalText: str
    normalizedText: str
    tokens: list[Token]
    appliedSteps: list[str]
    appliedConfiguration: AppliedConfiguration
    configurationHash: str
    pipelineVersion: str


class PersianNlpPipeline:
    def __init__(
        self,
        normalizer: Normalizer | None = None,
        tokenizer: PersianTokenizer | None = None,
        preprocessor: Preprocessor | None = None,
    ) -> None:
        self._normalizer = normalizer or Normalizer()
        self._tokenizer = tokenizer or PersianTokenizer()
        self._preprocessor = preprocessor or Preprocessor()

    @property
    def pipeline_version(self) -> str:
        return PIPELINE_VERSION

    @property
    def tokenizer_metadata(self):
        return self._tokenizer.metadata

    def is_ready(self) -> bool:
        try:
            return len(self._tokenizer.tokenize("سلام")) > 0
        except Exception:
            return False

    def _prepare(
        self,
        text: str,
        options: NormalizationOptions,
        *,
        require_tokens: bool,
    ) -> _PreparedText:
        normalized = self._normalizer.normalize(text, options)
        normalized_text = normalized.text
        applied_steps = list(normalized.appliedSteps)
        tokenizer_metadata = self._tokenizer.metadata
        tokens: list[Token] = []

        if require_tokens or options.removeStopWords:
            tokens = self._tokenizer.tokenize(normalized_text)

        if options.removeStopWords:
            removal = self._preprocessor.remove_stop_words(normalized_text, tokens)
            applied_steps.append("stop_words_removed")

            if removal.removedCount:
                normalized_text = removal.text
                tokens = self._tokenizer.tokenize(normalized_text)

        applied_configuration = AppliedConfiguration(
            normalization=options,
            tokenizer=tokenizer_metadata,
        )
        configuration_hash = compute_configuration_hash(options, tokenizer_metadata)

        return _PreparedText(
            originalText=text,
            normalizedText=normalized_text,
            tokens=tokens,
            appliedSteps=applied_steps,
            appliedConfiguration=applied_configuration,
            configurationHash=configuration_hash,
            pipelineVersion=PIPELINE_VERSION,
        )

    @staticmethod
    def _base_result(prepared: _PreparedText) -> dict[str, object]:
        return {
            "originalText": prepared.originalText,
            "normalizedText": prepared.normalizedText,
            "pipelineVersion": prepared.pipelineVersion,
            "configurationHash": prepared.configurationHash,
            "appliedSteps": prepared.appliedSteps,
            "appliedConfiguration": prepared.appliedConfiguration,
        }

    def normalize(
        self,
        text: str,
        options: NormalizationOptions,
    ) -> NormalizationResult:
        prepared = self._prepare(text, options, require_tokens=False)

        return NormalizationResult(**self._base_result(prepared))

    def tokenize(
        self,
        text: str,
        options: NormalizationOptions,
    ) -> TokenizationResult:
        prepared = self._prepare(text, options, require_tokens=True)

        return TokenizationResult(
            **self._base_result(prepared),
            tokens=prepared.tokens,
        )

    def statistics(
        self,
        text: str,
        options: NormalizationOptions,
        *,
        include_top_words: bool = False,
        top_words_limit: int = 20,
    ) -> StatisticsResult:
        prepared = self._prepare(text, options, require_tokens=True)
        statistics = compute_statistics(
            prepared.originalText,
            prepared.normalizedText,
            prepared.tokens,
            include_top_words=include_top_words,
            top_words_limit=top_words_limit,
        )

        return StatisticsResult(
            **self._base_result(prepared),
            statistics=statistics,
        )

    def process(
        self,
        text: str,
        options: NormalizationOptions,
    ) -> ProcessResult:
        prepared = self._prepare(text, options, require_tokens=True)
        statistics = compute_statistics(
            prepared.originalText,
            prepared.normalizedText,
            prepared.tokens,
        )

        return ProcessResult(
            **self._base_result(prepared),
            tokens=prepared.tokens,
            statistics=statistics,
        )
