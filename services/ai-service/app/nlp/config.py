"""NLP configuration models and reproducible configuration hashing."""

from __future__ import annotations

import hashlib
import json
from enum import Enum

from pydantic import BaseModel, ConfigDict

from app.nlp.version import PIPELINE_VERSION


class WhitespaceMode(str, Enum):
    collapse = "collapse"
    preserve = "preserve"


class DigitPolicy(str, Enum):
    preserve = "preserve"
    latin = "latin"
    persian = "persian"
    arabic = "arabic"


class NormalizationOptions(BaseModel):
    """Approved normalization policy. Every destructive option defaults to off."""

    model_config = ConfigDict(extra="forbid", frozen=True)

    whitespaceMode: WhitespaceMode = WhitespaceMode.collapse
    digitPolicy: DigitPolicy = DigitPolicy.preserve
    removeDiacritics: bool = False
    removeTatweel: bool = False
    removePunctuation: bool = False
    removeStopWords: bool = False
    lowercaseEnglish: bool = False


class TokenizerMetadata(BaseModel):
    model_config = ConfigDict(extra="forbid", frozen=True)

    implementation: str
    version: str
    adapterVersion: str


class AppliedConfiguration(BaseModel):
    model_config = ConfigDict(extra="forbid", frozen=True)

    normalization: NormalizationOptions
    tokenizer: TokenizerMetadata


def compute_configuration_hash(
    options: NormalizationOptions,
    tokenizer: TokenizerMetadata,
    pipeline_version: str = PIPELINE_VERSION,
) -> str:
    """Hash the canonical applied configuration with lower-case SHA-256."""

    payload = {
        "pipelineVersion": pipeline_version,
        "normalization": options.model_dump(mode="json"),
        "tokenizer": tokenizer.model_dump(mode="json"),
    }
    canonical = json.dumps(
        payload,
        ensure_ascii=False,
        sort_keys=True,
        separators=(",", ":"),
    )

    return hashlib.sha256(canonical.encode("utf-8")).hexdigest()
