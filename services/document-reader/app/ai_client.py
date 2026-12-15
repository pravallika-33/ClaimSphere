"""One call to an OpenAI-compatible chat service (Groq, Hugging Face, Ollama...), returning the model's JSON text.

A port of the C# OpenAiCompatibleTextService. The answer is untrusted: this service passes it back as text and the
C# API checks it. Every failure becomes AiUnavailableError with a message that is safe to show; provider details
only go to the log.
"""

import asyncio
import json
import logging
import re
from dataclasses import dataclass

import httpx2

from app.config import AiProvider

log = logging.getLogger("document_reader.ai")

MAX_RATE_LIMIT_WAIT_SECONDS = 30.0


class AiUnavailableError(Exception):
    """The AI couldn't give an answer. The message is safe to show to a customer or adjuster."""


@dataclass(frozen=True)
class AiRequest:
    provider: AiProvider
    model: str
    system_prompt: str
    user_text: str
    timeout_seconds: float
    image_data_urls: tuple[str, ...] = ()
    json_schema: dict | None = None
    max_tokens: int = 4000


# Strictest output mode first: an exact JSON schema, then plain JSON mode, then none. A provider that rejects a
# mode (400 or 422) gets the next one; the prompt always asks for JSON.
_JSON_SCHEMA, _JSON_OBJECT, _NONE = "json_schema", "json_object", "none"


async def complete_json(request: AiRequest, client: httpx2.AsyncClient) -> str:
    modes = [_JSON_SCHEMA, _JSON_OBJECT, _NONE] if request.json_schema is not None else [_JSON_OBJECT, _NONE]
    try:
        async with asyncio.timeout(request.timeout_seconds):
            status, body = await _send_with_modes(request, modes, client)
    except TimeoutError as ex:
        log.warning("AI provider %s/%s took too long.", request.provider.name, request.model)
        raise AiUnavailableError("The AI service took too long to answer.") from ex

    if not 200 <= status <= 299:
        log.warning("AI provider %s/%s returned %s: %s", request.provider.name, request.model, status, body[:500])
        if status == 402:
            raise AiUnavailableError("The AI service's free limit was reached. Try again later or choose another AI.")
        if status == 429:
            raise AiUnavailableError(
                "The AI service is busy. Try again in a minute."
                if _retry_after(None, body) is not None
                else "The AI service's free limit was reached. Try again later or choose another AI."
            )
        raise AiUnavailableError("The AI service returned an error.")

    try:
        content = json.loads(body)["choices"][0]["message"]["content"]
    except (ValueError, KeyError, IndexError, TypeError) as ex:
        raise AiUnavailableError("The AI service returned an answer ClaimSphere could not read.") from ex
    if not isinstance(content, str) or not content.strip():
        raise AiUnavailableError("The AI service returned an empty answer.")
    return _strip_code_fence(content)


async def _send_with_modes(request: AiRequest, modes: list[str], client: httpx2.AsyncClient) -> tuple[int, str]:
    status, body, waited, i = 0, "", False, 0
    while i < len(modes):
        status, body, retry_after = await _send(request, modes[i], client)

        # A per-minute limit ("try again in 16s", e.g. Groq's free tier) is waited out once, when the wait is short.
        if status == 429 and not waited and retry_after is not None and retry_after <= MAX_RATE_LIMIT_WAIT_SECONDS:
            waited = True
            log.info("AI model %s is rate limited; retrying in %.1fs.", request.model, retry_after)
            await asyncio.sleep(retry_after + 0.25)
            continue

        if status not in (400, 422):
            break
        log.info("AI model %s refused output mode %s; trying the next one.", request.model, modes[i])
        i += 1
    return status, body


async def _send(request: AiRequest, mode: str, client: httpx2.AsyncClient) -> tuple[int, str, float | None]:
    user_content: str | list = request.user_text
    if request.image_data_urls:
        user_content = [{"type": "text", "text": request.user_text}] + [
            {"type": "image_url", "image_url": {"url": url}} for url in request.image_data_urls
        ]

    payload: dict = {
        "model": request.model,
        "messages": [
            {"role": "system", "content": request.system_prompt},
            {"role": "user", "content": user_content},
        ],
        "temperature": 0.2,
        "max_tokens": request.max_tokens,
    }
    if mode == _JSON_SCHEMA:
        payload["response_format"] = {
            "type": "json_schema",
            "json_schema": {"name": "claimsphere_output", "strict": True, "schema": request.json_schema},
        }
    elif mode == _JSON_OBJECT:
        payload["response_format"] = {"type": "json_object"}

    headers = {"Authorization": f"Bearer {request.provider.token}"} if request.provider.token else {}
    try:
        response = await client.post(f"{request.provider.base_url}/chat/completions", json=payload, headers=headers)
    except httpx2.HTTPError as ex:
        log.warning(
            "AI provider %s/%s could not be reached: %s", request.provider.name, request.model, type(ex).__name__
        )
        raise AiUnavailableError(
            "The AI service took too long to answer."
            if isinstance(ex, httpx2.TimeoutException)
            else "The AI service could not be reached."
        ) from ex

    body = response.text
    return response.status_code, body, _retry_after(response, body) if response.status_code == 429 else None


def _retry_after(response: httpx2.Response | None, body: str) -> float | None:
    """From a Retry-After header (seconds), or the "Please try again in 16.35s" in the error body."""
    if response is not None:
        header = response.headers.get("retry-after", "")
        if header.replace(".", "", 1).isdigit():
            return float(header)

    m = re.search(r"try again in (?:(\d+)m)?(\d+(?:\.\d+)?)s", body, re.I)
    if not m:
        return None
    return (int(m.group(1)) * 60 if m.group(1) else 0) + float(m.group(2))


def _strip_code_fence(content: str) -> str:
    """Some models wrap JSON in ```json fences despite JSON mode."""
    trimmed = content.strip()
    if not trimmed.startswith("```"):
        return trimmed
    first_newline = trimmed.find("\n")
    last_fence = trimmed.rfind("```")
    return trimmed[first_newline + 1 : last_fence].strip() if 0 <= first_newline < last_fence else trimmed
