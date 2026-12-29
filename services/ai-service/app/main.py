"""FastAPI application entry point and factory."""

from __future__ import annotations

from fastapi import FastAPI

from app.api.errors import register_error_handlers
from app.api.middleware import CorrelationIdMiddleware
from app.api.routes.health import router as health_router
from app.api.v1.router import router as v1_router
from app.core.config import Settings, get_settings
from app.core.logging import configure_logging
from app.nlp.pipeline import PersianNlpPipeline


def create_app(settings: Settings | None = None) -> FastAPI:
    """Create the application with injectable settings for tests."""

    resolved = settings or get_settings()
    configure_logging(resolved.log_level)
    docs_enabled = resolved.docs_enabled

    app = FastAPI(
        title="ZabanLab AI Service",
        version=resolved.service_version,
        description=(
            "Internal service-to-service Persian NLP service for ZabanLab. "
            "Provides normalization, tokenization, preprocessing, statistics and "
            "a unified processing pipeline."
        ),
        docs_url="/docs" if docs_enabled else None,
        redoc_url=None,
        openapi_url="/openapi.json" if docs_enabled else None,
    )

    app.state.settings = resolved
    pipeline = PersianNlpPipeline()
    app.state.pipeline = pipeline
    app.state.readiness_check = pipeline.is_ready

    app.add_middleware(CorrelationIdMiddleware)
    register_error_handlers(app)

    app.include_router(health_router)
    app.include_router(v1_router)

    return app


app = create_app()
