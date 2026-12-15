"""The AI must get the same instructions from Python as from C#, or the two readers would answer differently."""

import re

from app import estimate_prompt
from tests.conftest import REPO_ROOT

CSHARP = (REPO_ROOT / "backend/ClaimSphere.Api/Services/Ai/DocumentAnalysisService.cs").read_text()


def _csharp_string(name: str) -> str:
    """The value of a C# string constant written as "..." + "..." pieces."""
    declaration = re.search(rf"\b{name}\s*=\s*(.*?);\s*$", CSHARP, re.S | re.M)
    assert declaration, f"{name} not found in DocumentAnalysisService.cs"
    pieces = re.findall(r'"((?:[^"\\]|\\.)*)"', declaration.group(1))
    return "".join(p.replace('\\"', '"').replace("\\n", "\n") for p in pieces)


def test_system_prompt_is_the_same_as_csharp():
    assert estimate_prompt.SYSTEM_PROMPT == _csharp_string("SystemPrompt")


def test_prompt_version_and_token_limit_are_the_same_as_csharp():
    assert estimate_prompt.PROMPT_VERSION == _csharp_string("PromptVersion")
    assert f"ExtractionMaxTokens = {estimate_prompt.MAX_TOKENS};" in CSHARP


def test_schema_asks_for_the_same_fields_and_categories_as_csharp():
    required = re.search(r"required = new\[\]\s*\{(.*?)\}", CSHARP, re.S).group(1)
    categories = re.search(r"@enum = new\[\] \{(.*?)\}", CSHARP, re.S).group(1)

    assert estimate_prompt.EXTRACTION_SCHEMA["required"] == re.findall(r'"(\w+)"', required)
    line_category = estimate_prompt.EXTRACTION_SCHEMA["properties"]["lines"]["items"]["properties"]["category"]
    assert line_category["enum"] == re.findall(r'"(\w+)"', categories)
