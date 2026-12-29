"""FastAPI dependencies."""

from __future__ import annotations

from fastapi import Request

from app.core.config import Settings
from app.core.security import verify_service_key


def get_request_settings(request: Request) -> Settings:
    return request.app.state.settings


def require_service_key(request: Request) -> None:
    """Protect internal API routes with the shared service Bearer key."""

    verify_service_key(
        get_request_settings(request),
        request.headers.get("authorization"),
    )
