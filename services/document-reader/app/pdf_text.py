"""The text of a PDF, as the AI or the layout rules get it.

Matches the C# EstimateContent.ExtractPdfText: every page's text, ligatures turned back into letters (NFKC), and
nothing when the PDF has too little text (e.g. a scanned page) or can't be opened.
"""

import io
import logging
import unicodedata

from pypdf import PdfReader

MINIMUM_READABLE_CHARACTERS = 40

# pypdf reports harmless oddities in real-world PDFs as warnings; they are not errors.
logging.getLogger("pypdf").setLevel(logging.ERROR)


def extract_pdf_text(pdf: bytes) -> str | None:
    try:
        reader = PdfReader(io.BytesIO(pdf))
        text = "\n".join(page.extract_text() or "" for page in reader.pages)
    except Exception:  # any unreadable or broken PDF: there is simply no text to read
        return None

    result = unicodedata.normalize("NFKC", text).strip()
    return result if len(result) >= MINIMUM_READABLE_CHARACTERS else None
