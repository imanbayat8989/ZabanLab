"""Shared response schemas for health, readiness, service info and errors."""

from __future__ import annotations

from typing import Any

from pydantic import BaseModel, Field


class HealthResponse(BaseModel):
    status: str = Field(description="Liveness state.")
    version: str = Field(description="Service version.")


class ReadinessResponse(BaseModel):
    status: str = Field(description="Readiness state.")
    version: str = Field(description="Service version.")
    pipelineVersion: str = Field(description="NLP pipeline version placeholder or version.")
    contractVersion: int = Field(description="Internal API contract version.")
    checks: dict[str, str] = Field(
        default_factory=dict,
        description="Readiness check names and states. No configuration values.",
    )


class ServiceInfoResponse(BaseModel):
    service: str
    version: str
    contractVersion: int
    pipelineVersion: str


class ErrorDetail(BaseModel):
    code: str
    message: str
    details: dict[str, Any] | None = None
    correlationId: str | None = None


class ErrorResponse(BaseModel):
    error: ErrorDetail
