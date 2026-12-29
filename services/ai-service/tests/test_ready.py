from __future__ import annotations

from fastapi import FastAPI
from fastapi.testclient import TestClient

from app.core.config import Settings
from app.main import create_app


def test_ready_returns_ready_without_authentication(client: TestClient) -> None:
    response = client.get("/ready")

    assert response.status_code == 200
    assert response.json() == {
        "status": "ready",
        "version": "0.1.0",
        "pipelineVersion": "persian_standard-1.0.0",
        "contractVersion": 1,
        "checks": {"pipeline": "ok"},
    }


def test_ready_returns_503_when_check_fails(
    app: FastAPI,
    client: TestClient,
) -> None:
    app.state.readiness_check = lambda: False

    response = client.get("/ready")

    assert response.status_code == 503
    body = response.json()
    assert body["status"] == "not_ready"
    assert body["checks"] == {"pipeline": "failed"}


def test_ready_hides_exception_details(
    app: FastAPI,
    client: TestClient,
) -> None:
    def fail() -> bool:
        raise RuntimeError("internal readiness secret")

    app.state.readiness_check = fail

    response = client.get("/ready")

    assert response.status_code == 503
    assert "internal readiness secret" not in response.text
    assert response.json()["status"] == "not_ready"


def test_health_endpoints_work_without_configured_service_key() -> None:
    settings = Settings(environment="test", service_api_key=None)

    with TestClient(create_app(settings)) as client:
        assert client.get("/health").status_code == 200
        assert client.get("/ready").status_code == 200
