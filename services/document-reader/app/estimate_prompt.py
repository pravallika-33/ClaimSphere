"""What the AI is asked when it reads a repair estimate, and the exact answer shape.

The same words as the C# DocumentAnalysisService.SystemPrompt and ExtractionSchema (prompt "estimate-analysis-v2");
tests/test_estimate_prompt.py fails if the two drift apart. The AI only extracts and classifies: the C# API checks
the answer, and benchmarks, support and money stay there.
"""

PROMPT_VERSION = "estimate-analysis-v2"
MAX_TOKENS = 2000

SYSTEM_PROMPT = (
    "You read auto-body repair estimates. Extract only what is printed; use null for anything not shown and never "
    "invent values. "
    "Repair lines are the parts and labour rows only; subtotal, tax, deductible and total rows are not lines (put the "
    'estimate total in "total"). '
    "For each repair line give the description as printed (the description text only: leave out the line number and "
    "any type, category or labour-type column), the amount in dollars as a number, and one category: "
    "BodyExterior (bumpers, panels, doors, hood, fenders, mirror assemblies, exterior body), "
    "Glass (windshield, windows, mirror glass), Lighting (headlamps, tail lamps, lighting), "
    "PaintRefinish (paint, refinish, blending), CalibrationElectronics (cameras, sensors, radar, ADAS calibration, "
    "electronics), "
    "or Other (maintenance, frame or structural repair, airbags and safety systems, anything else). "
    "dateOfLoss is the date the damage happened (yyyy-MM-dd), typeOfLoss the shop's wording (e.g. Collision, Hail), "
    "pointOfImpact the damaged area as printed (e.g. Front, Rear, Right side), plate the license plate. "
    'Respond with JSON only, in this shape: {"shopName":null,"estimateNumber":null,"estimateDate":null,'
    '"customerName":null,'
    '"claimNumber":null,"policyNumber":null,"vin":null,"plate":null,"vehicleYear":null,"vehicleMake":null,'
    '"vehicleModel":null,'
    '"dateOfLoss":null,"typeOfLoss":null,"pointOfImpact":null,'
    '"total":null,"lines":[{"description":"...","category":"BodyExterior","amount":0}]}. '
    "Use exactly these keys, add no others, and stop after the lines array."
)

PDF_USER_TEXT = "Repair estimate text:\n"
IMAGE_USER_TEXT = "The repair estimate is in the attached image."

_NULLABLE_STRING = {"type": ["string", "null"]}

EXTRACTION_SCHEMA = {
    "type": "object",
    "additionalProperties": False,
    "required": [
        "shopName",
        "estimateNumber",
        "estimateDate",
        "customerName",
        "claimNumber",
        "policyNumber",
        "vin",
        "plate",
        "vehicleYear",
        "vehicleMake",
        "vehicleModel",
        "dateOfLoss",
        "typeOfLoss",
        "pointOfImpact",
        "total",
        "lines",
    ],
    "properties": {
        "shopName": _NULLABLE_STRING,
        "estimateNumber": _NULLABLE_STRING,
        "estimateDate": _NULLABLE_STRING,
        "customerName": _NULLABLE_STRING,
        "claimNumber": _NULLABLE_STRING,
        "policyNumber": _NULLABLE_STRING,
        "vin": _NULLABLE_STRING,
        "plate": _NULLABLE_STRING,
        "vehicleMake": _NULLABLE_STRING,
        "vehicleModel": _NULLABLE_STRING,
        "dateOfLoss": _NULLABLE_STRING,
        "typeOfLoss": _NULLABLE_STRING,
        "pointOfImpact": _NULLABLE_STRING,
        "vehicleYear": {"type": ["integer", "null"]},
        "total": {"type": ["number", "null"]},
        "lines": {
            "type": "array",
            "items": {
                "type": "object",
                "additionalProperties": False,
                "required": ["description", "category", "amount"],
                "properties": {
                    "description": {"type": "string"},
                    "category": {
                        "type": "string",
                        "enum": [
                            "BodyExterior",
                            "Glass",
                            "Lighting",
                            "PaintRefinish",
                            "CalibrationElectronics",
                            "Other",
                        ],
                    },
                    "amount": {"type": "number"},
                },
            },
        },
    },
}
