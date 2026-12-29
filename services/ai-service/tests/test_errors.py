from __future__ import annotations

from fastapi import Depends, FastAPI
from fastapi.testclient import TestClient

from app.api.deps import require_service_key


def test_unknown_route_uses_error_shape(client: TestClient) -> None:
    response = client.get("/does-not-exist")

    assert response.status_code == 404
    error = response.json()["error"]
    assert error["code"] == "resource.not_found"
    assert error["message"] == "The requested resource was not found."
    assert error["correlationId"]


def test_method_not_allowed_uses_error_shape(client: TestClient) -> None:
    response = client.post("/health")

    assert response.status_code == 405
    assert response.json()["error"]["code"] == "request.method_not_allowed"


def test_validation_error_uses_error_shape_and_hides_input(
    app: FastAPI,
    client: TestClient,
    auth_headers: dict[str, str],
) -> None:
    @app.get("/api/v1/_test/validate")
    def validate(q: int, _: None = Depends(require_service_key)) -> dict[str, int]:
        return {"q": q}

    response = client.get(
        "/api/v1/_test/validate",
        params={"q": "secret-text-that-must-not-echo"},
        headers=auth_headers,
    )

    assert response.status_code == 422
    error = response.json()["error"]
    assert error["code"] == "request.validation_failed"
    assert error["message"] == "The request is invalid."
    assert "secret-text-that-must-not-echo" not in response.text
    assert error["details"]["errors"][0]["location"] == ["query", "q"]
    assert error["details"]["errors"][0]["type"]


def test_unexpected_error_returns_generic_500_and_hides_details(
    app: FastAPI,
    client: TestClient,
    auth_headers: dict[str, str],
) -> None:
    @app.get("/api/v1/_test/boom")
    def boom(_: None = Depends(require_service_key)) -> dict[str, str]:
        raise RuntimeError("internal detail that must not leak")

    response = client.get("/api/v1/_test/boom", headers=auth_headers)

    assert response.status_code == 500
    error = response.json()["error"]
    assert error["code"] == "server.unexpected_error"
    assert error["message"] == "An unexpected error occurred."
    assert "internal detail that must not leak" not in response.text
    assert response.headers["x-correlation-id"] == error["correlationId"]
