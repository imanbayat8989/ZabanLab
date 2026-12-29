"""Explicit NLP pipeline and adapter version constants.

Any behavior change to normalization, tokenization, preprocessing, statistics or
stop-word data needs a new pipeline version.
"""

from __future__ import annotations

PIPELINE_NAME = "persian_standard"
PIPELINE_SEMVER = "1.0.0"
PIPELINE_VERSION = f"{PIPELINE_NAME}-{PIPELINE_SEMVER}"

TOKENIZER_IMPLEMENTATION = "hazm"
TOKENIZER_ADAPTER_VERSION = "1"
