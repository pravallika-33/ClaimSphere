import json
from pathlib import Path

REPO_ROOT = Path(__file__).resolve().parents[3]
FIXTURES = Path(__file__).parent / "fixtures" / "estimates"

# What the C# reader (EstimateContent.ExtractPdfText + LayoutReading.ReadEstimate) gives for every sample
# estimate, written in the AI's answer shape. The Python reader must give exactly the same.
CSHARP_RESULTS = [json.loads(p.read_text()) for p in sorted(FIXTURES.glob("*.json"))]


def sample_pdf(relative: str) -> bytes:
    return (REPO_ROOT / relative).read_bytes()
