"""Environment-based configuration for the AI service.

Secrets use ``SecretStr`` so they are hidden from repr and logs. Protected routes
fail closed when the service key is missing in development or test. Outside
development and test, a missing or too-short key stops startup.
"""

from __future__ import annotations

from functools import lru_cache

from pydantic import Field, SecretStr, field_validator, model_validator
from pydantic_settings import BaseSettings, SettingsConfigDict

from app.nlp.version import PIPELINE_VERSION

MIN_SERVICE_KEY_LENGTH = 32
RELAXED_ENVIRONMENTS = frozenset({"development", "test", "testing"})
VALID_LOG_LEVELS = frozenset({"DEBUG", "INFO", "WARNING", "ERROR", "CRITICAL"})


class Settings(BaseSettings):
    model_config = SettingsConfigDict(
        env_prefix="AI_",
        env_file=".env",
        env_file_encoding="utf-8",
        extra="ignore",
        case_sensitive=False,
    )

    service_name: str = Field(default="zabanlab-ai-service", min_length=1, max_length=100)
    service_version: str = Field(default="0.1.0", min_length=1, max_length=32)
    environment: str = Field(default="development", min_length=1, max_length=32)
    log_level: str = Field(default="INFO", min_length=1, max_length=16)
    contract_version: int = Field(default=1, ge=1)
    pipeline_version: str = Field(default=PIPELINE_VERSION, min_length=1, max_length=64)

    max_text_length: int = Field(default=100_000, ge=1, le=1_000_000)
    max_batch_items: int = Field(default=100, ge=1, le=1_000)
    max_batch_characters: int = Field(default=1_000_000, ge=1, le=10_000_000)

    service_api_key: SecretStr | None = None

    @field_validator("environment")
    @classmethod
    def normalize_environment(cls, value: str) -> str:
        return value.strip().lower()

    @field_validator("log_level")
    @classmethod
    def normalize_log_level(cls, value: str) -> str:
        normalized = value.strip().upper()

        if normalized not in VALID_LOG_LEVELS:
            raise ValueError(
                "AI_LOG_LEVEL must be one of DEBUG, INFO, WARNING, ERROR, CRITICAL."
            )

        return normalized

    @model_validator(mode="after")
    def validate_service_key(self) -> "Settings":
        raw_key = self.configured_service_key

        if raw_key is not None:
            if raw_key != raw_key.strip():
                raise ValueError(
                    "AI_SERVICE_API_KEY must not contain leading or trailing whitespace."
                )

            if any(character.isspace() for character in raw_key):
                raise ValueError("AI_SERVICE_API_KEY must not contain whitespace.")

            if len(raw_key) < MIN_SERVICE_KEY_LENGTH:
                raise ValueError(
                    f"AI_SERVICE_API_KEY must have at least {MIN_SERVICE_KEY_LENGTH} characters."
                )

        if raw_key is None and not self.is_relaxed:
            raise ValueError(
                "AI_SERVICE_API_KEY is required outside development and test environments."
            )

        return self

    @property
    def is_relaxed(self) -> bool:
        """True in local development and test environments."""

        return self.environment in RELAXED_ENVIRONMENTS

    @property
    def docs_enabled(self) -> bool:
        """Expose framework docs only in relaxed environments."""

        return self.is_relaxed

    @property
    def configured_service_key(self) -> str | None:
        """Return the raw key only for constant-time comparison. Never log it."""

        if self.service_api_key is None:
            return None

        raw = self.service_api_key.get_secret_value()

        return raw if raw else None


@lru_cache
def get_settings() -> Settings:
    return Settings()
