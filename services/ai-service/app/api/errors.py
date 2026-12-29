"""Consistent JSON error responses.

Every error uses this shape:

    {"error": {"code": "...", "message": "...", "correlationId": "...", ...}}

Details never include full request bodies, document text, credentials or
internal stack traces.
"""

from __future__ import annotations

import logging
from typing import Any

from fastapi import FastAPI, Request
from fastapi.exceptions import RequestValidationError
from fastapi.responses import JSONResponse
from starlette.exceptions import HTTPException as StarletteHTTPException

from app.core.correlation import correlation_id_ctx
from app.core.errors import ServiceError

logger = logging.getLogger("app.errors")


def error_content(
    code: str,
    message: str,
    correlation_id: str | None = None,
    details: dict[str, Any] | None = None,
) -> dict[str, Any]:
    error: dict[str, Any] = {"code": code, "message": message}

    if details:
        error["details"] = details

    if correlation_id:
        error["correlationId"] = correlation_id

    return {"error": error}


def error_json_response(
    status_code: int,
    code: str,
    message: str,
    correlation_id: str | None = None,
    details: dict[str, Any] | None = None,
    headers: dict[str, str] | None = None,
) -> JSONResponse:
    return JSONResponse(
        status_code=status_code,
        content=error_content(code, message, correlation_id, details),
        headers=headers,
    )


def get_correlation_id(request: Request) -> str | None:
    return getattr(request.state, "correlation_id", None) or correlation_id_ctx.get()


async def _service_error_handler(request: Request, exc: ServiceError) -> JSONResponse:
    return error_json_response(
        status_code=exc.status_code,
        code=exc.code,
        message=exc.message,
        correlation_id=get_correlation_id(request),
        details=exc.details,
        headers=exc.headers,
    )


async def _http_exception_handler(
    request: Request,
    exc: StarletteHTTPException,
) -> JSONResponse:
    status_code = exc.status_code
    code, message = _http_error_details(status_code)
    headers = getattr(exc, "headers", None)

    return error_json_response(
        status_code=status_code,
        code=code,
        message=message,
        correlation_id=get_correlation_id(request),
        headers=headers,
    )


async def _validation_exception_handler(
    request: Request,
    exc: RequestValidationError,
) -> JSONResponse:
    # Keep only location, message and type. Do not echo input values.
    errors = [
        {
            "location": list(error.get("loc", ())),
            "message": error.get("msg", "Invalid value."),
            "type": error.get("type", "value_error"),
        }
        for error in exc.errors()
    ]

    return error_json_response(
        status_code=422,
        code="request.validation_failed",
        message="The request is invalid.",
        correlation_id=get_correlation_id(request),
        details={"errors": errors},
    )


async def _unexpected_exception_handler(request: Request, exc: Exception) -> JSONResponse:
    logger.error(
        "Unhandled application error",
        extra={
            "path": request.url.path,
            "exceptionType": type(exc).__name__,
            "correlationId": get_correlation_id(request),
        },
    )

    return error_json_response(
        status_code=500,
        code="server.unexpected_error",
        message="An unexpected error occurred.",
        correlation_id=get_correlation_id(request),
    )


def _http_error_details(status_code: int) -> tuple[str, str]:
    if status_code == 401:
        return "auth.unauthorized", "Authentication is required."
    if status_code == 403:
        return "auth.forbidden", "You are not allowed to do this."
    if status_code == 404:
        return "resource.not_found", "The requested resource was not found."
    if status_code == 405:
        return "request.method_not_allowed", "The request method is not allowed."
    if status_code == 422:
        return "request.validation_failed", "The request is invalid."
    if status_code == 413:
        return "request.too_large", "The request is too large."
    if status_code == 503:
        return "service.unavailable", "The service is not ready."
    return "http.error", "The request could not be completed."


def register_error_handlers(app: FastAPI) -> None:
    app.add_exception_handler(ServiceError, _service_error_handler)
    app.add_exception_handler(StarletteHTTPException, _http_exception_handler)
    app.add_exception_handler(RequestValidationError, _validation_exception_handler)
    app.add_exception_handler(Exception, _unexpected_exception_handler)
