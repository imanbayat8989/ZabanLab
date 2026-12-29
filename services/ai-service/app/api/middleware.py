"""Request correlation ID middleware and safe request logging."""

from __future__ import annotations

import logging
import time

from starlette.middleware.base import BaseHTTPMiddleware, RequestResponseEndpoint
from starlette.requests import Request
from starlette.responses import Response

from app.api.errors import error_json_response
from app.core.correlation import (
    CORRELATION_ID_HEADER,
    correlation_id_ctx,
    resolve_correlation_id,
)

logger = logging.getLogger("app.request")


class CorrelationIdMiddleware(BaseHTTPMiddleware):
    """Resolve or generate a correlation ID, echo it, and log request metadata."""

    async def dispatch(
        self,
        request: Request,
        call_next: RequestResponseEndpoint,
    ) -> Response:
        correlation_id = resolve_correlation_id(request.headers.get(CORRELATION_ID_HEADER))
        token = correlation_id_ctx.set(correlation_id)
        request.state.correlation_id = correlation_id
        response: Response | None = None
        started = time.perf_counter()

        try:
            response = await call_next(request)
        except Exception as exc:
            logger.exception(
                "Unhandled request error",
                extra={
                    "method": request.method,
                    "path": request.url.path,
                    "exceptionType": type(exc).__name__,
                    "correlationId": correlation_id,
                },
            )
            response = error_json_response(
                status_code=500,
                code="server.unexpected_error",
                message="An unexpected error occurred.",
                correlation_id=correlation_id,
            )
        finally:
            duration_ms = round((time.perf_counter() - started) * 1000, 3)
            logger.info(
                "Request completed",
                extra={
                    "method": request.method,
                    "path": request.url.path,
                    "status": response.status_code if response is not None else 500,
                    "durationMs": duration_ms,
                    "correlationId": correlation_id,
                },
            )
            correlation_id_ctx.reset(token)

        response.headers[CORRELATION_ID_HEADER] = correlation_id
        return response
