from __future__ import annotations

import pytest
from fastapi.testclient import TestClient

from app.core.config import Settings
from app.main import create_app
from app.nlp.version import PIPELINE_VERSION

NLP_ROUTES = [
    "/api/v1/normalize",
    "/api/v1/tokenize",
    "/api/v1/statistics",
    "/api/v1/process",
]
SIMPLE_PAYLOAD = {"text": "می\u200cرود به خانه."}
WRONG_KEY = "wrong-key-that-must-not-be-logged-000000000000"


def test_openapi_lists_nlp_routes(client: TestClient) -> None:
    response = client.get("/openapi.json")

    assert response.status_code == 200
    paths = response.json()["paths"]
    for route in NLP_ROUTES:
        assert route in paths
        assert "post" in paths[route]


@pytest.mark.parametrize("route", NLP_ROUTES)
def test_nlp_routes_require_authentication(client: TestClient, route: str) -> None:
    response = client.post(route, json=SIMPLE_PAYLOAD)

    assert response.status_code == 401
    assert response.headers["www-authenticate"] == "Bearer"
    error = response.json()["error"]
    assert error["code"] == "auth.unauthorized"
    assert "details" not in error


@pytest.mark.parametrize("route", NLP_ROUTES)
def test_nlp_routes_reject_wrong_key_without_echo(
    client: TestClient,
    route: str,
) -> None:
    response = client.post(
        route,
        json=SIMPLE_PAYLOAD,
        headers={"Authorization": f"Bearer {WRONG_KEY}"},
    )

    assert response.status_code == 401
    assert response.json()["error"]["code"] == "auth.unauthorized"
    assert WRONG_KEY not in response.text


@pytest.mark.parametrize("route", NLP_ROUTES)
def test_nlp_routes_fail_closed_when_service_key_missing(route: str) -> None:
    settings = Settings(environment="test", service_api_key=None)

    with TestClient(create_app(settings)) as client:
        response = client.post(route, json=SIMPLE_PAYLOAD)

    assert response.status_code == 503
    assert response.json()["error"]["code"] == "service.not_configured"


def test_normalize_endpoint_returns_expected_contract(
    client: TestClient,
    auth_headers: dict[str, str],
) -> None:
    response = client.post(
        "/api/v1/normalize",
        headers=auth_headers,
        json={"text": "  كتاب هاي من ۱۲۳ نفر هستند و مي\u200cروند به خانه.  "},
    )

    assert response.status_code == 200
    body = response.json()
    assert body["originalText"] == "  كتاب هاي من ۱۲۳ نفر هستند و مي\u200cروند به خانه.  "
    assert body["normalizedText"] == "کتاب های من ۱۲۳ نفر هستند و می\u200cروند به خانه."
    assert body["pipelineVersion"] == PIPELINE_VERSION
    assert body["serviceVersion"] == "0.1.0"
    assert body["appliedSteps"] == ["unicode_nfc", "arabic_yeh_kaf_map", "whitespace_collapse"]
    assert body["appliedConfiguration"]["normalization"] == {
        "whitespaceMode": "collapse",
        "digitPolicy": "preserve",
        "removeDiacritics": False,
        "removeTatweel": False,
        "removePunctuation": False,
        "removeStopWords": False,
        "lowercaseEnglish": False,
    }
    assert body["appliedConfiguration"]["tokenizer"] == {
        "implementation": "hazm",
        "version": "0.12.1",
        "adapterVersion": "1",
    }
    assert len(body["configurationHash"]) == 64


def test_tokenize_endpoint_returns_tokens_with_offsets(
    client: TestClient,
    auth_headers: dict[str, str],
) -> None:
    response = client.post(
        "/api/v1/tokenize",
        headers=auth_headers,
        json={"text": "می\u200cرود به خانه."},
    )

    assert response.status_code == 200
    body = response.json()
    assert body["normalizedText"] == "می\u200cرود به خانه."
    assert body["tokens"] == [
        {"index": 0, "text": "می\u200cرود", "type": "word", "start": 0, "end": 6},
        {"index": 1, "text": "به", "type": "word", "start": 7, "end": 9},
        {"index": 2, "text": "خانه", "type": "word", "start": 10, "end": 14},
        {"index": 3, "text": ".", "type": "punctuation", "start": 14, "end": 15},
    ]


def test_statistics_endpoint_returns_basic_statistics(
    client: TestClient,
    auth_headers: dict[str, str],
) -> None:
    response = client.post(
        "/api/v1/statistics",
        headers=auth_headers,
        json={"text": "می\u200cرود به خانه."},
    )

    assert response.status_code == 200
    statistics = response.json()["statistics"]
    assert statistics["rawCharacterCount"] == 15
    assert statistics["rawCharacterCountWithoutWhitespace"] == 13
    assert statistics["normalizedCharacterCount"] == 15
    assert statistics["normalizedCharacterCountWithoutWhitespace"] == 13
    assert statistics["tokenCount"] == 4
    assert statistics["wordTokenCount"] == 3
    assert statistics["sentenceCount"] == 1
    assert statistics["uniqueTokenCount"] == 4
    assert statistics["uniqueWordCount"] == 3
    assert statistics["averageWordLength"] == 4.0
    assert statistics["zwnjCount"] == 1
    assert statistics["topWords"] == []


def test_statistics_endpoint_supports_top_words(
    client: TestClient,
    auth_headers: dict[str, str],
) -> None:
    response = client.post(
        "/api/v1/statistics",
        headers=auth_headers,
        json={
            "text": "کتاب کتاب خانه خانه است",
            "includeTopWords": True,
            "topWordsLimit": 2,
        },
    )

    assert response.status_code == 200
    assert response.json()["statistics"]["topWords"] == [
        {"text": "خانه", "count": 2},
        {"text": "کتاب", "count": 2},
    ]


def test_process_endpoint_returns_unified_contract_and_is_deterministic(
    client: TestClient,
    auth_headers: dict[str, str],
) -> None:
    payload = {"text": "ایمیل من ali@example.com و سایت https://example.org/a?x=1 است 😊"}

    first = client.post("/api/v1/process", headers=auth_headers, json=payload)
    second = client.post("/api/v1/process", headers=auth_headers, json=payload)

    assert first.status_code == 200
    assert first.json() == second.json()
    body = first.json()
    assert body["originalText"] == payload["text"]
    assert body["normalizedText"] == payload["text"]
    assert body["pipelineVersion"] == PIPELINE_VERSION
    assert body["serviceVersion"] == "0.1.0"
    assert all(
        key in body
        for key in (
            "tokens",
            "statistics",
            "appliedConfiguration",
            "appliedSteps",
            "configurationHash",
        )
    )
    assert [token["type"] for token in body["tokens"]] == [
        "word",
        "word",
        "email",
        "word",
        "word",
        "url",
        "word",
        "emoji",
    ]
    assert body["statistics"]["emailTokenCount"] == 1
    assert body["statistics"]["urlTokenCount"] == 1
    assert body["statistics"]["emojiTokenCount"] == 1
    assert body["statistics"]["wordTokenCount"] == 5
    assert body["statistics"]["sentenceCount"] == 1


def test_process_endpoint_supports_mixed_text_and_options(
    client: TestClient,
    auth_headers: dict[str, str],
) -> None:
    text = "  كتاب هاي من ۱۲۳ نفر هستند و Python می\u200cنویسند.  "
    response = client.post(
        "/api/v1/process",
        headers=auth_headers,
        json={
            "text": text,
            "options": {
                "removeStopWords": True,
                "digitPolicy": "latin",
                "removePunctuation": True,
            },
        },
    )

    assert response.status_code == 200
    body = response.json()
    assert body["originalText"] == text
    assert body["normalizedText"] == "کتاب های 123 نفر هستند Python می\u200cنویسند"
    assert "stop_words_removed" in body["appliedSteps"]
    assert "digits_latin" in body["appliedSteps"]
    assert "punctuation_removed" in body["appliedSteps"]
    assert body["appliedConfiguration"]["normalization"]["removeStopWords"] is True
    assert body["appliedConfiguration"]["normalization"]["digitPolicy"] == "latin"
    assert "من" not in [token["text"] for token in body["tokens"]]
    assert all(token["type"] != "punctuation" for token in body["tokens"])
    assert body["statistics"]["numberTokenCount"] == 1
    assert body["statistics"]["zwnjCount"] == 1


@pytest.mark.parametrize("route", NLP_ROUTES)
@pytest.mark.parametrize("text", ["", "   \n\t  "])
def test_empty_and_whitespace_only_text_is_rejected(
    client: TestClient,
    auth_headers: dict[str, str],
    route: str,
    text: str,
) -> None:
    response = client.post(route, headers=auth_headers, json={"text": text})

    assert response.status_code == 422
    error = response.json()["error"]
    assert error["code"] == "request.validation_failed"
    assert error["message"] == "The request is invalid."
    assert error["details"]["errors"][0]["location"] == ["body", "text"]
    assert error["correlationId"]
    assert "Traceback" not in response.text


def test_oversized_text_is_rejected_with_configured_limit(
    service_key: str,
    auth_headers: dict[str, str],
) -> None:
    settings = Settings(
        environment="test",
        service_api_key=service_key,
        max_text_length=10,
    )
    app = create_app(settings)

    with TestClient(app) as client:
        response = client.post(
            "/api/v1/process",
            headers=auth_headers,
            json={"text": "سلام دنیا!"},  # 10 characters: accepted
        )
        too_long = client.post(
            "/api/v1/process",
            headers=auth_headers,
            json={"text": "سلام دنیا!ا"},  # 11 characters
        )

    assert response.status_code == 200
    assert too_long.status_code == 422
    error = too_long.json()["error"]
    assert error["code"] == "request.validation_failed"
    assert error["details"]["errors"][0]["type"] == "too_long"
    assert "10" in error["details"]["errors"][0]["message"]
    assert "Traceback" not in too_long.text


@pytest.mark.parametrize(
    "options",
    [
        {"digitPolicy": "roman"},
        {"whitespaceMode": "keep-everything"},
        {"removeDiacritics": "not-a-boolean"},
        {"removeStopWords": None},
        {"removeEverything": True},
    ],
)
def test_invalid_option_values_are_rejected(
    client: TestClient,
    auth_headers: dict[str, str],
    options: dict[str, object],
) -> None:
    response = client.post(
        "/api/v1/process",
        headers=auth_headers,
        json={"text": "سلام", "options": options},
    )

    assert response.status_code == 422
    error = response.json()["error"]
    assert error["code"] == "request.validation_failed"
    assert error["message"] == "The request is invalid."
    assert error["details"]["errors"]
    assert "Traceback" not in response.text


@pytest.mark.parametrize(
    "payload",
    [
        {},
        {"text": 123},
        {"text": "سلام", "unknown": True},
        {"text": "سلام", "options": None},
    ],
)
def test_invalid_payloads_are_rejected(
    client: TestClient,
    auth_headers: dict[str, str],
    payload: dict[str, object],
) -> None:
    response = client.post("/api/v1/process", headers=auth_headers, json=payload)

    assert response.status_code == 422
    error = response.json()["error"]
    assert error["code"] == "request.validation_failed"
    assert error["message"] == "The request is invalid."
    assert "Traceback" not in response.text


def test_top_words_limit_out_of_range_is_rejected(
    client: TestClient,
    auth_headers: dict[str, str],
) -> None:
    for limit in (0, 101):
        response = client.post(
            "/api/v1/statistics",
            headers=auth_headers,
            json={"text": "سلام دنیا", "includeTopWords": True, "topWordsLimit": limit},
        )
        assert response.status_code == 422
        assert response.json()["error"]["code"] == "request.validation_failed"


def test_service_key_is_not_exposed_in_nlp_responses(
    client: TestClient,
    auth_headers: dict[str, str],
    service_key: str,
) -> None:
    response = client.post(
        "/api/v1/process",
        headers=auth_headers,
        json={"text": "سلام دنیا."},
    )

    assert response.status_code == 200
    assert service_key not in response.text
