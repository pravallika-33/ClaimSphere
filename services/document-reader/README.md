# Document Reader (Python)

A small FastAPI service that reads repair estimates and returns what they say. The ClaimSphere C# API calls it,
checks every answer, saves it and makes every decision. This service stores nothing and decides nothing.

## How it reads an estimate

| Address | What it does |
|---|---|
| `POST /estimates/layout` | Reads an estimate whose layout ClaimSphere knows with plain rules: no AI, no cost, the same answer every time. `422 layout_not_recognised` for anything else |
| `POST /estimates/ai?provider=Groq&model=<model>&timeout_seconds=90` | Sends the PDF's text (or the photo) to the AI with ClaimSphere's prompt and returns the AI's answer as text, unchecked: the C# API checks it |
| `GET /health` | Up or not; needs no key |

- The file is the request body: `Content-Type` `application/pdf`, `image/jpeg` or `image/png`, at most 5 MB.
- Every reading address needs the shared key in the `X-Reader-Key` header.
- Errors are JSON: `{"error": "<code>", "message": "<safe to show>"}`.

Both answers have the same shape (the fields of the AI prompt in [app/estimate_prompt.py](app/estimate_prompt.py)).
The layout rules are a port of the C# `LayoutReading`. Tests check that all 22 sample estimates read exactly as the
C# reader reads them, and that the prompt is word for word the C# prompt.

## Settings (environment variables only)

| Variable | What |
|---|---|
| `READER_SHARED_KEY` | The key the C# API sends; at least 32 characters (`openssl rand -hex 32`). Without it, nothing is read |
| `READER_AI_<NAME>_BASE_URL` | An OpenAI-compatible AI service, e.g. `READER_AI_GROQ_BASE_URL=https://api.groq.com/openai/v1` |
| `READER_AI_<NAME>_TOKEN` | Its token (not needed for a local Ollama) |

The C# API chooses the provider and model; the addresses and tokens live only here, so a caller can't send this
service to another server. Never commit keys or tokens.

## Run it

Needs Python 3.12 or newer.

```bash
cd services/document-reader
python3 -m venv .venv
.venv/bin/pip install -r requirements-dev.txt
export READER_SHARED_KEY="<at least 32 characters>"
export READER_AI_GROQ_BASE_URL="https://api.groq.com/openai/v1"
export READER_AI_GROQ_TOKEN="<your Groq key>"
.venv/bin/uvicorn app.main:app --port 5050 --reload   # http://localhost:5050/health
```

## Test and check

```bash
.venv/bin/pytest                 # no AI or network needed: the AI service is faked
.venv/bin/ruff check .
.venv/bin/ruff format --check .
```

GitHub Actions runs the same three commands on every push.

## Check it against the C# reader

With the service running, `tools/ClaimSphere.ReaderCheck` reads every PDF in `sample-documents/` with the C#
reader and with this service, and compares what ClaimSphere stores, field by field (exit code 0 only when all match):

```bash
export READER_SHARED_KEY="<the key the service was started with>"
dotnet run --project tools/ClaimSphere.ReaderCheck                                   # layouts: 34 PDFs
dotnet run --project tools/ClaimSphere.ReaderCheck -- --ai Groq qwen/qwen3.8-27b     # plus 3 estimates by the AI
```

## Use it from ClaimSphere

The C# API uses the C# reader unless told otherwise. To switch to this service:

```bash
cd backend/ClaimSphere.Api
dotnet user-secrets set "DocumentReader:Engine" "Python"
dotnet user-secrets set "DocumentReader:SharedKey" "<the same key as READER_SHARED_KEY>"
```

On start the API logs which reader it uses. If this service is down or refuses the key, the C# reader takes over
and the API logs a warning; an AI failure inside this service is not retried, so the AI is never asked twice.
