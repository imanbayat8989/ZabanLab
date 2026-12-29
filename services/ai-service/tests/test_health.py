from __future__ import annotations

from fastapi import FastAPI
from fastapi.testclient import TestClient


def test_health_returns_ok_without_authentication(client: TestClient) -> None:
    response = client.get("/health")

    assert response.status_code == 200
    assert response.json() == {"status": "ok", "version": "0.1.0"}
    assert response.headers["content-type"].startswith("application/json")


def test_health_stays_live_when_readiness_fails(
    app: FastAPI,
    client: TestClient,
) -> None:
    app.state.readiness_check = lambda: False

    response = client.get("/health")

    assert response.status_code == 200
    assert response.json()["status"] == "ok"


def test_health_does_not_expose_configuration(
    client: TestClient,
    service_key: str,
) -> None:
    response = client.get("/health")

    assert service_key not in response.text
    assert "api_key" not in response.text.lower()
    assert "secret" not in response.text.lower()
