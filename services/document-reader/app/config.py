"""Settings, from environment variables only (never from files in the repository).

READER_SHARED_KEY            The key the C# API sends in X-Reader-Key. At least 32 characters; without it every
                             reading address refuses to work.
READER_AI_<NAME>_BASE_URL    An OpenAI-compatible AI service, e.g. READER_AI_GROQ_BASE_URL=https://api.groq.com/openai/v1.
READER_AI_<NAME>_TOKEN       Its token, when it needs one.

The C# API decides which provider and model may be used and sends their names. The addresses and tokens live
here, so a caller can never point this service at another server.
"""

import os
import re
from dataclasses import dataclass
from functools import lru_cache

MIN_SHARED_KEY_LENGTH = 32

# The same limit as the C# upload check (DocumentFileValidator.MaxFileSizeBytes).
MAX_FILE_BYTES = 5 * 1024 * 1024

# One AI call never waits longer than this, whatever the caller asks for.
MAX_AI_TIMEOUT_SECONDS = 120

_PROVIDER_NAME = re.compile(r"^[A-Za-z0-9]{1,40}$")


@dataclass(frozen=True)
class AiProvider:
    name: str
    base_url: str
    token: str | None


@dataclass(frozen=True)
class Settings:
    shared_key: str | None
    providers: dict[str, AiProvider]

    def provider(self, name: str) -> AiProvider | None:
        if not _PROVIDER_NAME.match(name or ""):
            return None
        return self.providers.get(name.upper())


def load_settings(environ: dict[str, str] | None = None) -> Settings:
    env = os.environ if environ is None else environ
    key = (env.get("READER_SHARED_KEY") or "").strip()

    providers: dict[str, AiProvider] = {}
    for variable, value in env.items():
        match = re.fullmatch(r"READER_AI_([A-Z0-9]+)_BASE_URL", variable)
        if match and value.strip():
            name = match.group(1)
            token = (env.get(f"READER_AI_{name}_TOKEN") or "").strip() or None
            providers[name] = AiProvider(name=name, base_url=value.strip().rstrip("/"), token=token)

    return Settings(shared_key=key if len(key) >= MIN_SHARED_KEY_LENGTH else None, providers=providers)


@lru_cache
def get_settings() -> Settings:
    return load_settings()
