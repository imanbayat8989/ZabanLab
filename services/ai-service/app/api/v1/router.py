"""Version 1 internal API router.

Every route under /api/v1 requires the service Bearer key. The info route
reports the contract; NLP routes implement normalization, tokenization,
statistics and unified processing.
"""

from __future__ import annotations

from fastapi import APIRouter, Depends, Request

from app.api.deps import require_service_key
from app.api.v1.routes.nlp import router as nlp_router
from app.schemas.common import ErrorResponse, ServiceInfoResponse

router = APIRouter(
    prefix="/api/v1",
    tags=["service"],
    dependencies=[Depends(require_service_key)],
)


@router.get(
    "/info",
    response_model=ServiceInfoResponse,
    responses={
        401: {"model": ErrorResponse},
        503: {"model": ErrorResponse},
    },
    summary="Returns internal service contract information.",
    description=(
        "Protected service-to-service endpoint. Returns the service name, version, "
        "contract version and pipeline version. No configuration values or secrets."
    ),
)
async def info(request: Request) -> ServiceInfoResponse:
    settings = request.app.state.settings

    return ServiceInfoResponse(
        service=settings.service_name,
        version=settings.service_version,
        contractVersion=settings.contract_version,
        pipelineVersion=settings.pipeline_version,
    )


router.include_router(nlp_router)
