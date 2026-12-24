"""Correlation ID context and validation."""

from __future__ import annotations

import re
import uuid
from contextvars import ContextVar

CORRELATION_ID_HEADER = "X-Correlation-ID"
correlation_id_ctx: ContextVar[str | None] = ContextVar("correlation_id", default=None)

_VALID_CORRELATION_ID = re.compile(r"^[A-Za-z0-9._-]{1,128}$")


def new_correlation_id() -> str:
    return uuid.uuid4().hex


def resolve_correlation_id(value: str | None) -> str:
    """Use a safe incoming ID or generate a new one."""

    if value is not None:
        candidate = value.strip()

        if _VALID_CORRELATION_ID.fullmatch(candidate):
            return candidate

    return new_correlation_id()
