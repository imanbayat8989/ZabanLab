from __future__ import annotations

import pytest
from fastapi.testclient import TestClient
from pydantic import ValidationError

from app.core.config import Settings
from app.main import create_app


def test_missing_key_returns_401_with_error_shape(client: TestClient) -> None:
    response = client.get("/api/v1/info")

    assert response.status_code == 401
    assert response.headers["www-authenticate"] == "Bearer"
    error = response.json()["error"]
    assert error["code"] == "auth.unauthorized"
    assert error["message"] == "A valid service API key is required."
    assert error["correlationId"]
    assert "details" not in error


def test_wrong_key_returns_401(client: TestClient) -> None:
    provided = "wrong-key-that-must-not-be-logged-000000000000"

    response = client.get(
        "/api/v1/info",
        headers={"Authorization": f"Bearer {provided}"},
    )

    assert response.status_code == 401
    assert response.json()["error"]["code"] == "auth.unauthorized"
    assert provided not in response.text


@pytest.mark.parametrize(
    "authorization",
    [
        "",
        "Basic abcdef",
        "Bearer",
        "Bearer two tokens",
    ],
)
def test_malformed_authorization_returns_401(
    client: TestClient,
    authorization: str,
) -> None:
    response = client.get("/api/v1/info", headers={"Authorization": authorization})

    assert response.status_code == 401
    assert response.json()["error"]["code"] == "auth.unauthorized"


def test_valid_key_returns_service_info(
    client: TestClient,
    auth_headers: dict[str, str],
    service_key: str,
) -> None:
    response = client.get("/api/v1/info", headers=auth_headers)

    assert response.status_code == 200
    assert response.json() == {
        "service": "zabanlab-ai-service",
        "version": "0.1.0",
        "contractVersion": 1,
        "pipelineVersion": "persian_standard-1.0.0",
    }
    assert service_key not in response.text


def test_bearer_scheme_is_case_insensitive(
    client: TestClient,
    service_key: str,
) -> None:
    response = client.get(
        "/api/v1/info",
        headers={"Authorization": f"bearer {service_key}"},
    )

    assert response.status_code == 200


def test_missing_configured_key_fails_closed_on_protected_route() -> None:
    settings = Settings(environment="test", service_api_key=None)

    with TestClient(create_app(settings)) as client:
        response = client.get("/api/v1/info")

        assert response.status_code == 503
        assert response.json()["error"]["code"] == "service.not_configured"
        assert client.get("/health").status_code == 200
        assert client.get("/ready").status_code == 200


def test_production_requires_service_key() -> None:
    with pytest.raises(ValidationError):
        Settings(environment="production", service_api_key=None)


def test_short_key_is_rejected_even_in_test(service_key: str) -> None:
    with pytest.raises(ValidationError):
        Settings(environment="test", service_api_key=service_key[:31])


@pytest.mark.parametrize(
    "bad_key",
    [
        " leading-space-service-key-0123456789abcdef",
        "trailing-space-service-key-0123456789abcdef ",
        "key with spaces inside that is long enough 123456",
    ],
)
def test_whitespace_in_key_is_rejected(bad_key: str) -> None:
    with pytest.raises(ValidationError):
        Settings(environment="test", service_api_key=bad_key)


def test_production_accepts_valid_key(service_key: str) -> None:
    settings = Settings(environment="production", service_api_key=service_key)

    assert settings.configured_service_key == service_key


def test_settings_repr_hides_service_key(
    test_settings: Settings,
    service_key: str,
) -> None:
    assert service_key not in repr(test_settings)
    assert service_key not in str(test_settings)
