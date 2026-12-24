from __future__ import annotations

import re

import pytest
from fastapi.testclient import TestClient

_CORRELATION_PATTERN = re.compile(r"^[A-Za-z0-9._-]{1,128}$")


def test_valid_incoming_correlation_id_is_echoed(client: TestClient) -> None:
    response = client.get(
        "/health",
        headers={"X-Correlation-ID": "req-abc_123.X"},
    )

    assert response.status_code == 200
    assert response.headers["x-correlation-id"] == "req-abc_123.X"


def test_missing_correlation_id_is_generated(client: TestClient) -> None:
    response = client.get("/health")

    correlation_id = response.headers.get("x-correlation-id")
    assert correlation_id is not None
    assert len(correlation_id) == 32
    assert _CORRELATION_PATTERN.fullmatch(correlation_id)


@pytest.mark.parametrize(
    "value",
    [
        "bad id",
        "bad$id",
        "x" * 129,
        "",
    ],
)
def test_unsafe_correlation_id_is_replaced(
    client: TestClient,
    value: str,
) -> None:
    response = client.get("/health", headers={"X-Correlation-ID": value})

    correlation_id = response.headers["x-correlation-id"]
    assert correlation_id != value
    assert _CORRELATION_PATTERN.fullmatch(correlation_id)


def test_error_response_uses_same_correlation_id(client: TestClient) -> None:
    response = client.get(
        "/does-not-exist",
        headers={"X-Correlation-ID": "cid-404"},
    )

    assert response.status_code == 404
    assert response.headers["x-correlation-id"] == "cid-404"
    assert response.json()["error"]["correlationId"] == "cid-404"
