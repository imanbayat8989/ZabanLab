"""Pure Persian NLP package.

No module in this package imports FastAPI, HTTP classes or application
settings. Milestone 5.2 implements normalization, tokenization, preprocessing,
statistics and the unified pipeline.
"""

from app.nlp.config import (
    AppliedConfiguration,
    DigitPolicy,
    NormalizationOptions,
    TokenizerMetadata,
    WhitespaceMode,
)
from app.nlp.pipeline import PersianNlpPipeline
from app.nlp.version import PIPELINE_VERSION

__all__ = [
    "AppliedConfiguration",
    "DigitPolicy",
    "NormalizationOptions",
    "PersianNlpPipeline",
    "PIPELINE_VERSION",
    "TokenizerMetadata",
    "WhitespaceMode",
]
