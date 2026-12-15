from app.pdf_text import extract_pdf_text
from tests.conftest import sample_pdf


def test_reads_the_text_of_a_sample_estimate():
    text = extract_pdf_text(sample_pdf("sample-documents/CL01/to-upload/camry-repair-estimate.pdf"))

    assert text is not None
    assert text.splitlines()[0] == "Bayside Auto Body"
    assert "# Description Type Amount" in text


def test_something_that_is_not_a_pdf_has_no_text():
    assert extract_pdf_text(b"this is not a pdf") is None
    assert extract_pdf_text(b"") is None


def test_a_cut_off_pdf_has_no_text():
    pdf = sample_pdf("sample-documents/CL01/to-upload/camry-repair-estimate.pdf")

    assert extract_pdf_text(pdf[:200]) is None
