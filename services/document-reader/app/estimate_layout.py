"""Reads repair estimates whose layout ClaimSphere knows, with plain rules: no AI, no cost, the same answer every time.

A port of the C# LayoutReading.ReadEstimate (version "layout-v1"). The answer has the same shape as the AI's
answer (see estimate_prompt.py), so the C# API checks both the same way. Returns None for anything that doesn't
match the layout; the AI reads those instead.
"""

import re
from decimal import Decimal, InvalidOperation

PROVIDER = "Layout rules"
VERSION = "layout-v1"

_ESTIMATE_SECTIONS = ("CUSTOMER", "VEHICLE", "DATE OF LOSS", "TYPE OF LOSS", "POINT OF IMPACT")

# The shop's line types, longest first, and the ClaimSphere category each maps to.
_LINE_TYPES = (
    ("Electronics / ADAS", "CalibrationElectronics"),
    ("Safety systems", "Other"),
    ("Electronics", "CalibrationElectronics"),
    ("Maintenance", "Other"),
    ("Structural", "Other"),
    ("Refinish", "PaintRefinish"),
    ("Lighting", "Lighting"),
    ("Glass", "Glass"),
    ("Body", "BodyExterior"),
)

_TABLE_HEADER = "# Description Type Amount"


def read_estimate(text: str) -> dict | None:
    number = _match(text, r"(?:Estimate|Supplement) no\.:\s*(\S+)")
    table_start = text.find(_TABLE_HEADER)
    if number is None or table_start < 0 or not re.search(r"^(REPAIR ESTIMATE|SUPPLEMENT \d+ TO ESTIMATE)", text, re.M):
        return None

    table = text[table_start:]
    lines = _read_lines(table)
    total = _money(_match(table, r"^Total\s+(\$[\d,]+\.\d{2})", re.M))
    if not lines or total is None or abs(sum(amount for _, _, amount in lines) - total) > Decimal("0.01"):
        return None  # unexpected table: let the AI read it

    sections = _sections(text[:table_start], _ESTIMATE_SECTIONS)
    customer = sections.get("CUSTOMER", [])
    vehicle = sections.get("VEHICLE", [])
    vehicle_line = re.match(r"^(?P<year>\d{4})\s+(?P<make>\S+)\s+(?P<model>.+)$", vehicle[0] if vehicle else "")
    claim = _value(customer, "Insurance claim:")

    return {
        "shopName": text.split("\n")[0].strip(),
        "estimateNumber": number,
        "estimateDate": _match(text, r"^Date:\s*(\d{4}-\d{2}-\d{2})", re.M),
        "customerName": customer[0] if customer else None,
        "claimNumber": None if claim is None or claim.lower().startswith("not") else claim,
        "policyNumber": _value(customer, "Policy:"),
        "vin": _value(vehicle, "VIN:"),
        "plate": _value(vehicle, "Plate:"),
        "vehicleYear": int(vehicle_line["year"]) if vehicle_line else None,
        "vehicleMake": vehicle_line["make"] if vehicle_line else None,
        "vehicleModel": vehicle_line["model"].strip() if vehicle_line else None,
        "dateOfLoss": _join(sections.get("DATE OF LOSS")),
        "typeOfLoss": _join(sections.get("TYPE OF LOSS")),
        "pointOfImpact": _join(sections.get("POINT OF IMPACT")),
        "total": float(total),
        "lines": [
            {"description": description, "category": category, "amount": float(amount)}
            for description, category, amount in lines
        ],
    }


def _read_lines(table: str) -> list[tuple[str, str, Decimal]] | None:
    """Rows start with their number; a long type can wrap onto the next line ("Electronics /" "ADAS $390.00")."""
    rows: list[str] = []
    for raw in table.split("\n")[1:]:
        line = raw.strip()
        if line.startswith("Total"):
            break
        if not line:
            continue
        if re.match(r"^\d+\s", line):
            rows.append(line)
        elif rows:
            rows[-1] += " " + line
        else:
            return None

    result = []
    for row in rows:
        m = re.match(r"^\d+\s+(?P<rest>.+?)\s+(?P<amount>\$[\d,]+\.\d{2})$", row)
        if not m:
            return None
        rest = m["rest"]
        line_type = next(((t, c) for t, c in _LINE_TYPES if rest.endswith(" " + t)), None)
        if line_type is None:
            return None
        type_name, category = line_type
        result.append((rest[: -(len(type_name) + 1)].strip(), category, _money(m["amount"])))
    return result


def _sections(text: str, headings: tuple[str, ...]) -> dict[str, list[str]]:
    """Lines under each known heading (a heading is a line on its own), until the next heading."""
    result: dict[str, list[str]] = {}
    current: list[str] | None = None
    for raw in text.split("\n"):
        line = raw.strip()
        if line in headings:
            current = result[line] = []
            continue
        if line and current is not None:
            current.append(line)
    return result


def _value(lines: list[str], label: str) -> str | None:
    line = next((x for x in lines if x.startswith(label)), None)
    value = line[len(label) :].strip() if line is not None else ""
    return value or None


def _join(lines: list[str] | None) -> str | None:
    if lines is None:
        return None
    return " ".join(lines).strip() or None


def _match(text: str, pattern: str, flags: int = 0) -> str | None:
    m = re.search(pattern, text, flags)
    return m.group(1).strip() if m else None


def _money(value: str | None) -> Decimal | None:
    if value is None:
        return None
    try:
        return Decimal(value.replace("$", "").replace(",", ""))
    except InvalidOperation:
        return None
