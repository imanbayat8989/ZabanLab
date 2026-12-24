"""Service-to-service authentication.

This is separate from end-user JWT authentication. Python never accepts or
validates ZabanLab user tokens.
"""

from __future__ import annotations

import hmac

from app.core.config import Settings
from app.core.errors import ServiceError


def verify_service_key(settings: Settings, authorization: str | None) -> None:
    """Validate a Bearer service key in constant time.

    A missing configuration fails closed with 503 so the service keeps its
    health endpoints but never accepts processing calls.
    """

    expected = settings.configured_service_key

    if expected is None:
        raise ServiceError(
            status_code=503,
            code="service.not_configured",
            message="Service authentication is not configured.",
            headers={"WWW-Authenticate": "Bearer"},
        )

    if not authorization:
        raise ServiceError(
            status_code=401,
            code="auth.unauthorized",
            message="A valid service API key is required.",
            headers={"WWW-Authenticate": "Bearer"},
        )

    parts = authorization.split()

    if len(parts) != 2 or parts[0].lower() != "bearer" or not parts[1]:
        raise ServiceError(
            status_code=401,
            code="auth.unauthorized",
            message="A valid service API key is required.",
            headers={"WWW-Authenticate": "Bearer"},
        )

    provided = parts[1].encode("utf-8")
    expected_bytes = expected.encode("utf-8")

    if not hmac.compare_digest(provided, expected_bytes):
        raise ServiceError(
            status_code=401,
            code="auth.unauthorized",
            message="A valid service API key is required.",
            headers={"WWW-Authenticate": "Bearer"},
        )
