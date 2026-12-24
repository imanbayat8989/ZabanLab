from __future__ import annotations

from fastapi import FastAPI
from fastapi.testclient import TestClient

from app.core.config import Settings
from app.main import app as module_app
from app.main import create_app


def test_create_app_uses_given_settings(test_settings: Settings) -> None:
    app = create_app(test_settings)

    assert isinstance(app, FastAPI)
    assert app.title == "ZabanLab AI Service"
    assert app.version == "0.1.0"
    assert app.state.settings is test_settings
    assert callable(app.state.readiness_check)


def test_module_entry_point_is_a_fastapi_app() -> None:
    assert isinstance(module_app, FastAPI)


def test_openapi_lists_foundation_routes(client: TestClient) -> None:
    response = client.get("/openapi.json")

    assert response.status_code == 200
    paths = response.json()["paths"]
    assert "/health" in paths
    assert "/ready" in paths
    assert "/api/v1/info" in paths


def test_production_disables_framework_docs(service_key: str) -> None:
    settings = Settings(environment="production", service_api_key=service_key)
    app = create_app(settings)

    assert app.docs_url is None
    assert app.redoc_url is None
    assert app.openapi_url is None

    with TestClient(app) as client:
        assert client.get("/health").status_code == 200
        response = client.get("/docs")
        assert response.status_code == 404
        assert response.json()["error"]["code"] == "resource.not_found"


def test_settings_load_from_environment(
    monkeypatch: object,
    service_key: str,
) -> None:
    monkeypatch.setenv("AI_ENVIRONMENT", "test")  # type: ignore[attr-defined]
    monkeypatch.setenv("AI_SERVICE_API_KEY", service_key)  # type: ignore[attr-defined]
    monkeypatch.setenv("AI_LOG_LEVEL", "debug")  # type: ignore[attr-defined]
    monkeypatch.setenv("AI_CONTRACT_VERSION", "2")  # type: ignore[attr-defined]

    settings = Settings()

    assert settings.environment == "test"
    assert settings.log_level == "DEBUG"
    assert settings.contract_version == 2
    assert settings.configured_service_key == service_key
