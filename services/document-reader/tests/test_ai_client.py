"""The AI call against a fake AI service (no network, no tokens)."""

import asyncio
import json

import httpx2
import pytest

from app.ai_client import AiRequest, AiUnavailableError, complete_json
from app.config import AiProvider

PROVIDER = AiProvider(name="GROQ", base_url="https://ai.example/v1", token="secret-token")


def _request(**changes) -> AiRequest:
    values = dict(
        provider=PROVIDER,
        model="some-model",
        system_prompt="Read it.",
        user_text="Repair estimate text:\n...",
        timeout_seconds=5,
        json_schema={"type": "object"},
        max_tokens=2000,
    )
    values.update(changes)
    return AiRequest(**values)


def _reply(content: str) -> httpx2.Response:
    return httpx2.Response(200, json={"choices": [{"message": {"content": content}}]})


def _run(handler, request: AiRequest | None = None) -> str:
    async def go():
        async with httpx2.AsyncClient(transport=httpx2.MockTransport(handler)) as client:
            return await complete_json(request or _request(), client)

    return asyncio.run(go())


def test_sends_the_prompt_schema_and_token_and_returns_the_answer():
    seen = []

    def handler(request: httpx2.Request) -> httpx2.Response:
        seen.append(request)
        return _reply('{"total": 840}')

    assert _run(handler) == '{"total": 840}'
    sent = json.loads(seen[0].content)
    assert str(seen[0].url) == "https://ai.example/v1/chat/completions"
    assert seen[0].headers["authorization"] == "Bearer secret-token"
    assert sent["model"] == "some-model"
    assert sent["messages"][0] == {"role": "system", "content": "Read it."}
    assert sent["response_format"]["type"] == "json_schema"
    assert sent["max_tokens"] == 2000


def test_a_photo_is_sent_as_an_image():
    seen = []

    def handler(request: httpx2.Request) -> httpx2.Response:
        seen.append(json.loads(request.content))
        return _reply("{}")

    _run(handler, _request(user_text="The repair estimate is in the attached image.", image_data_urls=("data:x",)))
    content = seen[0]["messages"][1]["content"]
    assert content[0] == {"type": "text", "text": "The repair estimate is in the attached image."}
    assert content[1] == {"type": "image_url", "image_url": {"url": "data:x"}}


def test_a_provider_that_refuses_json_schema_gets_plain_json_mode():
    modes = []

    def handler(request: httpx2.Request) -> httpx2.Response:
        mode = json.loads(request.content).get("response_format", {}).get("type", "none")
        modes.append(mode)
        return httpx2.Response(400, text="unsupported") if mode == "json_schema" else _reply("{}")

    assert _run(handler) == "{}"
    assert modes == ["json_schema", "json_object"]


def test_a_short_rate_limit_is_waited_out_once():
    calls = []

    def handler(request: httpx2.Request) -> httpx2.Response:
        calls.append(1)
        if len(calls) == 1:
            return httpx2.Response(429, text="Rate limit reached. Please try again in 0.01s.")
        return _reply("{}")

    assert _run(handler) == "{}"
    assert len(calls) == 2


def test_a_code_fence_around_the_json_is_removed():
    assert _run(lambda r: _reply('```json\n{"total": 1}\n```')) == '{"total": 1}'


@pytest.mark.parametrize(
    ("response", "message"),
    [
        (httpx2.Response(402, text="pay"), "free limit was reached"),
        (httpx2.Response(429, text="quota exceeded"), "free limit was reached"),
        (httpx2.Response(500, text="boom"), "returned an error"),
        (httpx2.Response(200, text="not json"), "could not read"),
        (_reply("   "), "empty answer"),
    ],
)
def test_failures_become_safe_messages(response, message):
    with pytest.raises(AiUnavailableError, match=message):
        _run(lambda r: response)


def test_an_unreachable_service_is_a_safe_message():
    def handler(request: httpx2.Request) -> httpx2.Response:
        raise httpx2.ConnectError("refused", request=request)

    with pytest.raises(AiUnavailableError, match="could not be reached"):
        _run(handler)


def test_a_slow_service_hits_the_time_limit():
    async def handler(request: httpx2.Request) -> httpx2.Response:
        await asyncio.sleep(2)
        return _reply("{}")

    with pytest.raises(AiUnavailableError, match="took too long"):
        _run(handler, _request(timeout_seconds=0.05))
