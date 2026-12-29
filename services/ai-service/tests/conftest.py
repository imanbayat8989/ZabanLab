from __future__ import annotations

from collections.abc import Iterator

import pytest
from fastapi import FastAPI
from fastapi.testclient import TestClient

from app.core.config import Settings
from app.main import create_app

# Test-only value. It is not a real credential and must never be used outside tests.
TEST_SERVICE_KEY = "test-only-service-key-0123456789abcdef"


@pytest.fixture
def service_key() -> str:
    return TEST_SERVICE_KEY


@pytest.fixture
def auth_headers(service_key: str) -> dict[str, str]:
    return {"Authorization": f"Bearer {service_key}"}


@pytest.fixture
def test_settings(service_key: str) -> Settings:
    return Settings(
        environment="test",
        service_api_key=service_key,
        log_level="INFO",
        service_version="0.1.0",
    )


@pytest.fixture
def app(test_settings: Settings) -> FastAPI:
    return create_app(test_settings)


@pytest.fixture
def client(app: FastAPI) -> Iterator[TestClient]:
    with TestClient(app, raise_server_exceptions=False) as test_client:
        yield test_client
