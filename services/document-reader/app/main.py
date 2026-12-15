"""The Document Reader web service.

Only the ClaimSphere C# API calls it, with the shared key in X-Reader-Key. The file is the request body (a PDF,
JPEG or PNG, at most 5 MB) and is never stored. The service reads; the C# API checks every answer, saves it and
makes all decisions.

POST /estimates/layout               Read a known estimate layout with plain rules (no AI).
POST /estimates/ai?provider=&model=  Ask the AI. The answer comes back as text, unchecked: the C# API checks it.

Errors are JSON: {"error": "<code>", "message": "<safe to show>"}.
"""

import base64
import hmac
import logging
import re
from collections.abc import AsyncIterator
from contextlib import asynccontextmanager
from typing import Annotated

import httpx2
from fastapi import Depends, FastAPI, Header, Query, Request
from fastapi.exceptions import RequestValidationError
from fastapi.responses import JSONResponse

from app import __version__, estimate_layout, estimate_prompt
from app.ai_client import AiRequest, AiUnavailableError, complete_json
from app.config import MAX_AI_TIMEOUT_SECONDS, MAX_FILE_BYTES, Settings, get_settings
from app.pdf_text import extract_pdf_text

log = logging.getLogger("document_reader")

PDF, JPEG, PNG = "application/pdf", "image/jpeg", "image/png"
_MODEL_NAME = re.compile(r"^[\w.:/@+-]{1,200}$")


@asynccontextmanager
async def lifespan(app: FastAPI) -> AsyncIterator[None]:
    async with httpx2.AsyncClient(timeout=MAX_AI_TIMEOUT_SECONDS) as client:
        app.state.ai_http = client
        yield


app = FastAPI(
    title="ClaimSphere Document Reader",
    version=__version__,
    lifespan=lifespan,
    # No public API docs page: only the ClaimSphere API calls this service.
    docs_url=None,
    redoc_url=None,
    openapi_url=None,
)


class ReaderError(Exception):
    def __init__(self, status: int, error: str, message: str):
        super().__init__(message)
        self.status, self.error, self.message = status, error, message


@app.exception_handler(ReaderError)
async def _reader_error(_: Request, ex: ReaderError) -> JSONResponse:
    return JSONResponse(status_code=ex.status, content={"error": ex.error, "message": ex.message})


@app.exception_handler(RequestValidationError)
async def _bad_request(_: Request, ex: RequestValidationError) -> JSONResponse:
    fields = ", ".join(str(e["loc"][-1]) for e in ex.errors())
    return JSONResponse(status_code=400, content={"error": "bad_request", "message": f"Missing or invalid: {fields}."})


@app.get("/health")
def health() -> dict[str, str]:
    """Tells the C# API (and Docker) that the service is up."""
    return {"status": "ok", "service": "document-reader", "version": __version__}


def require_key(
    settings: Annotated[Settings, Depends(get_settings)],
    x_reader_key: Annotated[str | None, Header()] = None,
) -> Settings:
    if settings.shared_key is None:
        raise ReaderError(503, "not_configured", "The document reader has no shared key set up.")
    if not x_reader_key or not hmac.compare_digest(x_reader_key.encode(), settings.shared_key.encode()):
        raise ReaderError(401, "unauthorized", "Missing or wrong reader key.")
    return settings


async def read_file(request: Request) -> tuple[bytes, str]:
    """The request body, checked: a PDF, JPEG or PNG, not empty, at most 5 MB (stops reading past the limit)."""
    content_type = request.headers.get("content-type", "").split(";")[0].strip().lower()
    if content_type not in (PDF, JPEG, PNG):
        raise ReaderError(415, "unsupported_type", "Send a PDF, JPEG or PNG file.")
    declared = request.headers.get("content-length", "")
    if declared.isdigit() and int(declared) > MAX_FILE_BYTES:
        raise ReaderError(413, "too_large", "The file is larger than 5 MB.")

    body = bytearray()
    async for chunk in request.stream():
        body.extend(chunk)
        if len(body) > MAX_FILE_BYTES:
            raise ReaderError(413, "too_large", "The file is larger than 5 MB.")
    if not body:
        raise ReaderError(400, "empty_file", "The file is empty.")
    return bytes(body), content_type


def get_ai_http(request: Request) -> httpx2.AsyncClient:
    return request.app.state.ai_http


Authorized = Annotated[Settings, Depends(require_key)]


@app.post("/estimates/layout")
async def read_estimate_layout(_: Authorized, request: Request) -> dict:
    data, content_type = await read_file(request)
    text = extract_pdf_text(data) if content_type == PDF else None
    extraction = estimate_layout.read_estimate(text) if text else None
    if extraction is None:
        log.info("estimate layout: not recognised (%d bytes, %s)", len(data), content_type)
        raise ReaderError(422, "layout_not_recognised", "ClaimSphere's rules can't read this estimate's layout.")

    log.info("estimate layout: read (%d bytes, %d lines)", len(data), len(extraction["lines"]))
    return {
        "method": "layout",
        "provider": estimate_layout.PROVIDER,
        "version": estimate_layout.VERSION,
        "extraction": extraction,
    }


@app.post("/estimates/ai")
async def read_estimate_ai(
    settings: Authorized,
    request: Request,
    ai_http: Annotated[httpx2.AsyncClient, Depends(get_ai_http)],
    provider: Annotated[str, Query(max_length=40)],
    model: Annotated[str, Query(max_length=200)],
    timeout_seconds: Annotated[float, Query(gt=0)] = 90,
) -> dict:
    ai_provider = settings.provider(provider)
    if ai_provider is None:
        raise ReaderError(400, "provider_not_configured", f"'{provider}' is not set up on the document reader.")
    if not _MODEL_NAME.match(model):
        raise ReaderError(400, "bad_model", "The model name is not valid.")

    data, content_type = await read_file(request)
    if content_type == PDF:
        text = extract_pdf_text(data)
        if text is None:
            raise ReaderError(422, "no_text", "This PDF has no readable text (it may be a scanned page).")
        user_text, images = estimate_prompt.PDF_USER_TEXT + text, ()
    else:
        image_url = f"data:{content_type};base64,{base64.b64encode(data).decode()}"
        user_text, images = estimate_prompt.IMAGE_USER_TEXT, (image_url,)

    ai_request = AiRequest(
        provider=ai_provider,
        model=model,
        system_prompt=estimate_prompt.SYSTEM_PROMPT,
        user_text=user_text,
        timeout_seconds=min(timeout_seconds, MAX_AI_TIMEOUT_SECONDS),
        image_data_urls=images,
        json_schema=estimate_prompt.EXTRACTION_SCHEMA,
        max_tokens=estimate_prompt.MAX_TOKENS,
    )
    try:
        answer = await complete_json(ai_request, ai_http)
    except AiUnavailableError as ex:
        raise ReaderError(502, "ai_unavailable", str(ex)) from ex

    log.info("estimate ai: answered by %s/%s (%d bytes in)", ai_provider.name, model, len(data))
    return {
        "method": "ai",
        "provider": provider,
        "model": model,
        "promptVersion": estimate_prompt.PROMPT_VERSION,
        "answer": answer,
    }
