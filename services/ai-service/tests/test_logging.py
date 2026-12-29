from __future__ import annotations

import json
import logging

from fastapi.testclient import TestClient

from app.core.correlation import correlation_id_ctx
from app.core.logging import JsonFormatter, configure_logging


def _record(message: str = "Hello %s") -> logging.LogRecord:
    return logging.LogRecord(
        name="app.test",
        level=logging.INFO,
        pathname=__file__,
        lineno=1,
        msg=message,
        args=("world",) if "%s" in message else (),
        exc_info=None,
    )


def test_json_formatter_outputs_structured_fields() -> None:
    record = _record()
    record.correlationId = "cid-123"
    record.method = "GET"
    record.status = 200

    payload = json.loads(JsonFormatter().format(record))

    assert payload["message"] == "Hello world"
    assert payload["level"] == "INFO"
    assert payload["logger"] == "app.test"
    assert payload["correlationId"] == "cid-123"
    assert payload["method"] == "GET"
    assert payload["status"] == 200
    assert payload["timestamp"].endswith("Z")


def test_json_formatter_uses_context_correlation_id() -> None:
    token = correlation_id_ctx.set("ctx-456")

    try:
        payload = json.loads(JsonFormatter().format(_record("Plain message")))
    finally:
        correlation_id_ctx.reset(token)

    assert payload["correlationId"] == "ctx-456"


def test_configure_logging_is_idempotent() -> None:
    configure_logging("INFO")
    configure_logging("DEBUG")

    root = logging.getLogger()
    handlers = [
        handler
        for handler in root.handlers
        if getattr(handler, "_zabanlab_json_handler", False)
    ]

    assert len(handlers) == 1
    assert isinstance(handlers[0].formatter, JsonFormatter)
    assert root.level == logging.DEBUG


def test_request_logs_do_not_contain_service_key(
    caplog: object,
    client: TestClient,
    auth_headers: dict[str, str],
    service_key: str,
) -> None:
    with caplog.at_level(logging.INFO):  # type: ignore[attr-defined]
        response = client.get("/api/v1/info", headers=auth_headers)

    assert response.status_code == 200
    assert service_key not in caplog.text  # type: ignore[attr-defined]
    completed = [
        record
        for record in caplog.records  # type: ignore[attr-defined]
        if record.getMessage() == "Request completed"
    ]
    assert completed
    assert getattr(completed[0], "correlationId", None)
    assert getattr(completed[0], "path", None) == "/api/v1/info"
