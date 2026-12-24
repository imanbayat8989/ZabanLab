"""Liveness and readiness endpoints for container probes."""

from __future__ import annotations

import logging

from fastapi import APIRouter, Request
from fastapi.responses import JSONResponse

from app.schemas.common import HealthResponse, ReadinessResponse

logger = logging.getLogger("app.health")

router = APIRouter(tags=["health"])


@router.get(
    "/health",
    response_model=HealthResponse,
    summary="Liveness probe.",
    description=(
        "Returns 200 while the process is alive. Needs no authentication and exposes "
        "only the service status and version."
    ),
)
async def health(request: Request) -> HealthResponse:
    settings = request.app.state.settings

    return HealthResponse(status="ok", version=settings.service_version)


@router.get(
    "/ready",
    response_model=ReadinessResponse,
    responses={503: {"model": ReadinessResponse}},
    summary="Readiness probe.",
    description=(
        "Returns 200 when the foundation is ready to accept work and 503 otherwise. "
        "Needs no authentication and exposes no configuration values."
    ),
)
async def ready(request: Request) -> ReadinessResponse | JSONResponse:
    settings = request.app.state.settings

    try:
        is_ready = bool(request.app.state.readiness_check())
    except Exception:
        logger.exception("Readiness check failed")
        is_ready = False

    payload = ReadinessResponse(
        status="ready" if is_ready else "not_ready",
        version=settings.service_version,
        pipelineVersion=settings.pipeline_version,
        contractVersion=settings.contract_version,
        checks={"foundation": "ok" if is_ready else "failed"},
    )

    if is_ready:
        return payload

    return JSONResponse(status_code=503, content=payload.model_dump())
