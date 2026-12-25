"""Authenticated internal Persian NLP endpoints under /api/v1."""

from __future__ import annotations

from fastapi import APIRouter, Request

from app.core.config import Settings
from app.core.errors import ServiceError
from app.nlp.pipeline import PersianNlpPipeline
from app.schemas.common import ErrorResponse
from app.schemas.nlp import (
    NormalizeResponse,
    ProcessResponse,
    StatisticsRequest,
    StatisticsResponse,
    TextRequest,
    TokenizeResponse,
)

router = APIRouter(tags=["nlp"])

_ERROR_RESPONSES = {
    401: {"model": ErrorResponse},
    422: {"model": ErrorResponse},
    503: {"model": ErrorResponse},
}


def _validate_text(text: str, settings: Settings) -> None:
    if not text or not text.strip():
        raise ServiceError(
            status_code=422,
            code="request.validation_failed",
            message="The request is invalid.",
            details={
                "errors": [
                    {
                        "location": ["body", "text"],
                        "message": "Text must not be empty or whitespace-only.",
                        "type": "value_error",
                    }
                ]
            },
        )

    if len(text) > settings.max_text_length:
        raise ServiceError(
            status_code=422,
            code="request.validation_failed",
            message="The request is invalid.",
            details={
                "errors": [
                    {
                        "location": ["body", "text"],
                        "message": (
                            f"Text must not be longer than {settings.max_text_length} characters."
                        ),
                        "type": "too_long",
                    }
                ]
            },
        )


def _pipeline(request: Request) -> PersianNlpPipeline:
    return request.app.state.pipeline


def _response_payload(result, settings: Settings) -> dict[str, object]:
    return {
        **result.model_dump(),
        "serviceVersion": settings.service_version,
    }


def _settings_and_pipeline(
    text: str,
    request: Request,
) -> tuple[Settings, PersianNlpPipeline]:
    settings = request.app.state.settings
    _validate_text(text, settings)
    return settings, _pipeline(request)


@router.post(
    "/normalize",
    response_model=NormalizeResponse,
    responses=_ERROR_RESPONSES,
    summary="Normalizes Persian text with the approved policy.",
    description=(
        "Protected internal endpoint. Applies NFC, Arabic Yeh/Kaf mapping and "
        "whitespace normalization by default. Optional destructive switches are "
        "independently configurable and off by default."
    ),
)
def normalize(payload: TextRequest, request: Request) -> NormalizeResponse:
    settings, pipeline = _settings_and_pipeline(payload.text, request)
    result = pipeline.normalize(payload.text, payload.options)
    return NormalizeResponse(**_response_payload(result, settings))


@router.post(
    "/tokenize",
    response_model=TokenizeResponse,
    responses=_ERROR_RESPONSES,
    summary="Normalizes and tokenizes Persian text.",
    description=(
        "Protected internal endpoint. Returns predictable word, number, "
        "punctuation, URL, email, mention, hashtag, emoji and symbol tokens with "
        "Unicode code-point offsets in the normalized text."
    ),
)
def tokenize(payload: TextRequest, request: Request) -> TokenizeResponse:
    settings, pipeline = _settings_and_pipeline(payload.text, request)
    result = pipeline.tokenize(payload.text, payload.options)
    return TokenizeResponse(**_response_payload(result, settings))


@router.post(
    "/statistics",
    response_model=StatisticsResponse,
    responses=_ERROR_RESPONSES,
    summary="Returns basic statistics for Persian text.",
    description=(
        "Protected internal endpoint. Counts use Unicode code points. Token and "
        "word counts come from the same tokenizer as /tokenize and /process."
    ),
)
def statistics(payload: StatisticsRequest, request: Request) -> StatisticsResponse:
    settings, pipeline = _settings_and_pipeline(payload.text, request)
    result = pipeline.statistics(
        payload.text,
        payload.options,
        include_top_words=payload.includeTopWords,
        top_words_limit=payload.topWordsLimit,
    )
    return StatisticsResponse(**_response_payload(result, settings))


@router.post(
    "/process",
    response_model=ProcessResponse,
    responses=_ERROR_RESPONSES,
    summary="Runs the unified Persian NLP pipeline.",
    description=(
        "Protected internal endpoint. Returns original text, normalized text, "
        "tokens, statistics, applied configuration, pipeline version and a "
        "configuration hash."
    ),
)
def process(payload: TextRequest, request: Request) -> ProcessResponse:
    settings, pipeline = _settings_and_pipeline(payload.text, request)
    result = pipeline.process(payload.text, payload.options)
    return ProcessResponse(**_response_payload(result, settings))
