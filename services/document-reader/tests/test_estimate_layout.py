import pytest

from app.estimate_layout import read_estimate
from app.pdf_text import extract_pdf_text
from tests.conftest import CSHARP_RESULTS, sample_pdf


def test_there_is_a_csharp_result_for_every_sample_estimate():
    assert len(CSHARP_RESULTS) == 22
    assert sum(r["layout"] is not None for r in CSHARP_RESULTS) == 21


@pytest.mark.parametrize("expected", CSHARP_RESULTS, ids=[r["file"].split("/", 1)[1] for r in CSHARP_RESULTS])
def test_reads_every_sample_estimate_exactly_like_csharp(expected):
    text = extract_pdf_text(sample_pdf(expected["file"]))

    assert (text is not None) == expected["readableText"]
    assert read_estimate(text or "") == expected["layout"]


ESTIMATE = """Bayside Auto Body
REPAIR ESTIMATE
Estimate no.: E-1
Date: 2026-09-10
CUSTOMER
Jordan Lee
Insurance claim: not yet filed
Policy: PA01
VEHICLE
2022 Toyota Camry SE
VIN: 4T1G11AK0NU000001
# Description Type Amount
1 Rear bumper cover Body $450.00
2 Rear camera calibration Electronics /
ADAS $390.00
Total $840.00
"""


def test_reads_fields_wrapped_types_and_a_claim_not_yet_filed():
    result = read_estimate(ESTIMATE)

    assert result is not None
    assert result["claimNumber"] is None
    assert (result["vehicleYear"], result["vehicleMake"], result["vehicleModel"]) == (2022, "Toyota", "Camry SE")
    assert result["lines"] == [
        {"description": "Rear bumper cover", "category": "BodyExterior", "amount": 450.0},
        {"description": "Rear camera calibration", "category": "CalibrationElectronics", "amount": 390.0},
    ]
    assert result["total"] == 840.0
    assert result["dateOfLoss"] is None


def test_lines_that_dont_add_up_to_the_total_go_to_the_ai():
    assert read_estimate(ESTIMATE.replace("Total $840.00", "Total $900.00")) is None


def test_an_unknown_line_type_goes_to_the_ai():
    assert read_estimate(ESTIMATE.replace("Body $450.00", "Upholstery $450.00")) is None


def test_another_layout_goes_to_the_ai():
    assert read_estimate("Some Garage\nINVOICE\nInvoice no.: 7\nParts and labour $100.00") is None
    assert read_estimate(ESTIMATE.replace("REPAIR ESTIMATE", "QUOTE")) is None
