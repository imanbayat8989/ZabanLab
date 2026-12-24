"""JSON logging for the AI service.

Log records contain request metadata and correlation IDs. Never pass document
text, headers, settings or secrets to the logger.
"""

from __future__ import annotations

import json
import logging
import sys
from datetime import datetime, timezone
from typing import Any

from app.core.correlation import correlation_id_ctx

_RESERVED_RECORD_KEYS = frozenset(
    set(vars(logging.makeLogRecord({}))) | {"message", "asctime", "color_message"}
)


class JsonFormatter(logging.Formatter):
    """Format log records as one JSON object per line."""

    def format(self, record: logging.LogRecord) -> str:
        timestamp = datetime.fromtimestamp(record.created, tz=timezone.utc).isoformat()
        payload: dict[str, Any] = {
            "timestamp": timestamp.replace("+00:00", "Z"),
            "level": record.levelname,
            "logger": record.name,
            "message": record.getMessage(),
        }

        correlation_id = getattr(record, "correlationId", None) or correlation_id_ctx.get()

        if correlation_id:
            payload["correlationId"] = correlation_id

        for key, value in record.__dict__.items():
            if key in _RESERVED_RECORD_KEYS or key in payload or key == "correlationId":
                continue

            if key.startswith("_"):
                continue

            payload[key] = value

        if record.exc_info:
            payload["exception"] = self.formatException(record.exc_info)

        return json.dumps(payload, ensure_ascii=False, default=str)


def configure_logging(level: str = "INFO") -> None:
    """Configure one JSON handler on the root logger without duplicating it."""

    root = logging.getLogger()
    root.setLevel(level)

    handler = next(
        (
            existing
            for existing in root.handlers
            if getattr(existing, "_zabanlab_json_handler", False)
        ),
        None,
    )

    if handler is None:
        handler = logging.StreamHandler(sys.stdout)
        handler.setFormatter(JsonFormatter())
        setattr(handler, "_zabanlab_json_handler", True)
        root.addHandler(handler)
    else:
        handler.setFormatter(JsonFormatter())
