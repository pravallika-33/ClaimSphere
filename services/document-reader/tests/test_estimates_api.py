"""The two reading addresses, end to end through the web app, with a fake AI service."""

import json

import httpx2
import pytest
from fastapi.testclient import TestClient

from app.config import MAX_FILE_BYTES, get_settings, load_settings
from app.main import app, get_ai_http
from tests.conftest import CSHARP_RESULTS, sample_pdf

KEY = "k" * 40
ESTIMATE_PDF = "sample-documents/CL01/to-upload/camry-repair-estimate.pdf"
HOME_ESTIMATE_PDF = "sample-documents/home/1-jordan-kitchen-fire/later/maple-ave-contractor-estimate.pdf"
PDF = {"Content-Type": "application/pdf", "X-Reader-Key": KEY}

ai_calls: list[dict] = []


def fake_ai(request: httpx2.Request) -> httpx2.Response:
    ai_calls.append(json.loads(request.content))
    return httpx2.Response(200, json={"choices": [{"message": {"content": '{"total": 1480}'}}]})


@pytest.fixture(autouse=True)
def setup():
    ai_calls.clear()
    environment = {
        "READER_SHARED_KEY": KEY,
        "READER_AI_GROQ_BASE_URL": "https://ai.example/v1",
        "READER_AI_GROQ_TOKEN": "t",
    }
    app.dependency_overrides[get_settings] = lambda: load_settings(environment)
    app.dependency_overrides[get_ai_http] = lambda: httpx2.AsyncClient(transport=httpx2.MockTransport(fake_ai))
    yield
    app.dependency_overrides.clear()


client = TestClient(app)


def test_layout_reads_a_known_estimate_like_csharp():
    expected = next(r["layout"] for r in CSHARP_RESULTS if r["file"] == ESTIMATE_PDF)

    response = client.post("/estimates/layout", content=sample_pdf(ESTIMATE_PDF), headers=PDF)

    assert response.status_code == 200
    body = response.json()
    assert (body["method"], body["provider"], body["version"]) == ("layout", "Layout rules", "layout-v1")
    assert body["extraction"] == expected
    assert ai_calls == []


def test_layout_refuses_a_layout_it_doesnt_know():
    response = client.post("/estimates/layout", content=sample_pdf(HOME_ESTIMATE_PDF), headers=PDF)

    assert response.status_code == 422
    assert response.json()["error"] == "layout_not_recognised"


def test_layout_refuses_a_photo():
    headers = {"Content-Type": "image/jpeg", "X-Reader-Key": KEY}
    response = client.post("/estimates/layout", content=b"\xff\xd8\xff fake jpeg", headers=headers)

    assert response.status_code == 422


def test_ai_sends_the_pdf_text_and_returns_the_answer_unchecked():
    response = client.post("/estimates/ai?provider=Groq&model=m-1", content=sample_pdf(HOME_ESTIMATE_PDF), headers=PDF)

    assert response.status_code == 200
    assert response.json() == {
        "method": "ai",
        "provider": "Groq",
        "model": "m-1",
        "promptVersion": "estimate-analysis-v2",
        "answer": '{"total": 1480}',
    }
    assert ai_calls[0]["messages"][1]["content"].startswith("Repair estimate text:\nRaritan Home Restoration\n")


def test_ai_sends_a_photo_as_an_image():
    headers = {"Content-Type": "image/png", "X-Reader-Key": KEY}
    response = client.post("/estimates/ai?provider=groq&model=m-1", content=b"\x89PNG fake", headers=headers)

    assert response.status_code == 200
    image = ai_calls[0]["messages"][1]["content"][1]["image_url"]["url"]
    assert image.startswith("data:image/png;base64,")


def test_ai_refuses_a_provider_that_isnt_set_up():
    response = client.post("/estimates/ai?provider=OpenAI&model=m", content=sample_pdf(ESTIMATE_PDF), headers=PDF)

    assert response.status_code == 400
    assert response.json()["error"] == "provider_not_configured"
    assert ai_calls == []


@pytest.mark.parametrize("provider", ["../etc", "Groq?x=1", "x" * 41])
def test_ai_refuses_odd_provider_names(provider):
    response = client.post("/estimates/ai", params={"provider": provider, "model": "m"}, content=b"%PDF", headers=PDF)

    assert response.status_code == 400
    assert ai_calls == []


def test_ai_refuses_an_odd_model_name():
    response = client.post("/estimates/ai", params={"provider": "Groq", "model": "a b"}, content=b"%PDF", headers=PDF)

    assert response.json()["error"] == "bad_model"


def test_ai_needs_provider_and_model():
    response = client.post("/estimates/ai", content=sample_pdf(ESTIMATE_PDF), headers=PDF)

    assert response.status_code == 400
    assert response.json()["error"] == "bad_request"


def test_ai_reports_a_pdf_without_text():
    response = client.post("/estimates/ai?provider=Groq&model=m", content=b"%PDF-1.7 broken", headers=PDF)

    assert response.status_code == 422
    assert response.json()["error"] == "no_text"
    assert ai_calls == []


def test_ai_failure_is_a_502_with_a_safe_message():
    app.dependency_overrides[get_ai_http] = lambda: httpx2.AsyncClient(
        transport=httpx2.MockTransport(lambda r: httpx2.Response(500, text="internal details"))
    )

    response = client.post("/estimates/ai?provider=Groq&model=m", content=sample_pdf(ESTIMATE_PDF), headers=PDF)

    assert response.status_code == 502
    assert response.json() == {"error": "ai_unavailable", "message": "The AI service returned an error."}


# The shared key and the file checks -----------------------------------------------------------------------------


@pytest.mark.parametrize("path", ["/estimates/layout", "/estimates/ai?provider=Groq&model=m"])
@pytest.mark.parametrize("key", [None, "wrong", KEY[:-1]])
def test_a_missing_or_wrong_key_is_refused(path, key):
    headers = {"Content-Type": "application/pdf"} | ({"X-Reader-Key": key} if key else {})

    response = client.post(path, content=sample_pdf(ESTIMATE_PDF), headers=headers)

    assert response.status_code == 401
    assert ai_calls == []


@pytest.mark.parametrize("key", ["", "too-short"])
def test_without_a_proper_shared_key_nothing_is_read(key):
    app.dependency_overrides[get_settings] = lambda: load_settings({"READER_SHARED_KEY": key})

    response = client.post("/estimates/layout", content=sample_pdf(ESTIMATE_PDF), headers=PDF)

    assert response.status_code == 503
    assert response.json()["error"] == "not_configured"


def test_health_needs_no_key():
    assert client.get("/health").status_code == 200


@pytest.mark.parametrize("content_type", ["text/plain", "application/octet-stream", "image/gif", ""])
def test_other_file_types_are_refused(content_type):
    response = client.post(
        "/estimates/layout", content=b"data", headers={"Content-Type": content_type, "X-Reader-Key": KEY}
    )

    assert response.status_code == 415


def test_an_empty_file_is_refused():
    response = client.post("/estimates/layout", content=b"", headers=PDF)

    assert response.status_code == 400
    assert response.json()["error"] == "empty_file"


def test_a_file_over_5_mb_is_refused():
    response = client.post("/estimates/layout", content=b"0" * (MAX_FILE_BYTES + 1), headers=PDF)

    assert response.status_code == 413
    assert response.json()["error"] == "too_large"


def test_a_file_of_exactly_5_mb_is_accepted_for_reading():
    response = client.post("/estimates/layout", content=b"0" * MAX_FILE_BYTES, headers=PDF)

    assert response.status_code == 422  # read, just not an estimate
