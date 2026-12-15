using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using ClaimSphere.Api.Models;
using ClaimSphere.Api.Services.Ai;
using ClaimSphere.Api.Services.Intake;

namespace ClaimSphere.Api.Services;

// A document uploaded after the claim was submitted, compared with what the claim says (A2).
// ClaimSphere compares; the document was only read. The rows are information for the adjuster:
// nothing on the claim changes because of a difference.
public static class LateDocumentComparison
{
    private static readonly CultureInfo Us = CultureInfo.GetCultureInfo("en-US");
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private const string CustomersAnswer = " · customer's answer";
    public const string PhotoTaken = "Photo taken";
    public const string PhotoPlace = "Place";

    // The photo rows that come from the camera's own data (the ClaimSphere review); the others
    // come from what the AI saw (the AI review).
    public static bool IsCameraRow(ComparisonRow row) => row.Field is PhotoTaken or PhotoPlace;

    // claim needs Vehicle loaded. Empty when the reading can't be used.
    public static List<ComparisonRow> Compare(ClaimDocumentType type, string extractedJson, Claim claim)
    {
        var answered = AnsweredByCustomer(claim.IntakeJson);
        string Mark(string value, params string[] fieldIds) => fieldIds.Any(answered.Contains) ? value + CustomersAnswer : value;

        return type switch
        {
            ClaimDocumentType.PoliceReport when JsonSerializer.Deserialize<PoliceReportExtraction>(extractedJson, Json) is { } p => Police(p, claim, Mark),
            ClaimDocumentType.RepairEstimate when JsonSerializer.Deserialize<RepairEstimateExtraction>(extractedJson, Json) is { } e => Estimate(e, claim, Mark),
            ClaimDocumentType.DamagePhoto when JsonSerializer.Deserialize<PhotoExtraction>(extractedJson, Json) is { } ph => Photo(ph, claim, Mark),
            _ => new List<ComparisonRow>(),
        };
    }

    private static List<ComparisonRow> Police(PoliceReportExtraction p, Claim claim, Func<string, string[], string> mark)
    {
        var rows = new List<ComparisonRow>
        {
            DateRow("Date", claim, p.Date, mark),
        };

        var time = TimeOnly.TryParseExact(p.Time ?? "", "HH:mm", Us, DateTimeStyles.None, out var t) ? t : (TimeOnly?)null;
        rows.Add(new ComparisonRow("Time", mark(Time(claim.IncidentTime), new[] { IntakeFieldIds.IncidentTime }), time is null ? null : Time(time.Value),
            time is null ? ComparisonResult.Missing
            : Math.Abs((claim.IncidentTime.ToTimeSpan() - time.Value.ToTimeSpan()).TotalMinutes) <= 60 ? ComparisonResult.Match
            : ComparisonResult.Mismatch));

        // The same place when the report's ZIP or town appears in the claim's location.
        var location = claim.IncidentLocation;
        var samePlace = (p.Zip is not null && location.Contains(p.Zip, StringComparison.Ordinal))
            || (p.City is not null && location.Contains(p.City, StringComparison.OrdinalIgnoreCase));
        rows.Add(new ComparisonRow("Location", mark(location, new[] { IntakeFieldIds.Street, IntakeFieldIds.City, IntakeFieldIds.Zip }), p.LocationText,
            p.LocationText is null || (p.Zip is null && p.City is null) ? ComparisonResult.Missing
            : samePlace ? ComparisonResult.Match : ComparisonResult.Mismatch));

        rows.Add(VehicleRow(claim, p.Vin, p.Plate));

        // On the claim this fact means damage the customer caused to others. A named other driver
        // alone doesn't say that (they may be the one who hit the customer), so it's context;
        // only property damage the report states contradicts a claim that says no.
        var propertyOnReport = p.OtherPropertyDamaged == true;
        var partyOnReport = p.OtherParty is not null;
        var otherResult = claim.Auto!.OtherPropertyDamaged
            ? propertyOnReport || partyOnReport ? ComparisonResult.Match
              : p.OtherPropertyDamaged == false ? ComparisonResult.Mismatch : ComparisonResult.Missing
            : propertyOnReport ? ComparisonResult.Mismatch
              : partyOnReport ? ComparisonResult.Context
              : p.OtherPropertyDamaged == false ? ComparisonResult.Match : ComparisonResult.Missing;
        rows.Add(new ComparisonRow("Another vehicle or property damaged", mark(YesNo(claim.Auto!.OtherPropertyDamaged), new[] { IntakeFieldIds.OtherPropertyDamaged }),
            propertyOnReport ? $"Yes{(p.OtherPropertyDetails is null ? "" : $" · {p.OtherPropertyDetails}")}"
            : partyOnReport ? $"Other driver: {p.OtherParty}"
            : p.OtherPropertyDamaged == false ? "No" : null,
            otherResult));

        rows.Add(new ComparisonRow("Someone else injured", mark(YesNo(claim.Auto!.OtherPersonInjured), new[] { IntakeFieldIds.OtherPersonInjured }),
            p.Injuries is null ? null : p.Injuries.Value ? p.InjuryDetails ?? "Yes" : "None reported",
            p.Injuries is null ? ComparisonResult.Missing : p.Injuries == claim.Auto!.OtherPersonInjured ? ComparisonResult.Match : ComparisonResult.Mismatch));

        // The claim's fact is "towing or a rental": a car not towed may still need a rental.
        rows.Add(new ComparisonRow("Towed", mark(YesNo(claim.Auto!.NeededTowingOrRental), new[] { IntakeFieldIds.NeededTowingOrRental }),
            p.Towed is null ? null : YesNo(p.Towed.Value),
            p.Towed is null ? ComparisonResult.Missing
            : p.Towed == claim.Auto!.NeededTowingOrRental ? ComparisonResult.Match
            : p.Towed == true ? ComparisonResult.Mismatch : ComparisonResult.Context));
        return rows;
    }

    private static List<ComparisonRow> Estimate(RepairEstimateExtraction e, Claim claim, Func<string, string[], string> mark)
    {
        var total = e.Total ?? (e.Lines.Count > 0 ? e.Lines.Sum(l => l.Amount) : null);
        var area = IntakeDraftBuilder.MapDamagedArea(e.PointOfImpact);
        return new List<ComparisonRow>
        {
            VehicleRow(claim, e.Vin, e.Plate),
            DateRow("Date of loss", claim, e.DateOfLoss, mark),
            new("Damaged area", claim.Auto!.DamagedArea is null ? "Not recorded" : mark(claim.Auto!.DamagedArea, new[] { IntakeFieldIds.DamagedArea }), e.PointOfImpact,
                area is null ? ComparisonResult.Missing
                : claim.Auto!.DamagedArea is null ? ComparisonResult.Context
                : area == claim.Auto!.DamagedArea ? ComparisonResult.Match : ComparisonResult.Mismatch),
            new("Cost", claim.EstimatedLossAmount is { } loss ? loss.ToString("C0", Us) : "Not known yet", total?.ToString("C2", Us), ComparisonResult.Context),
        };
    }

    // A photo's own date is a check, not a fact: taken before the incident, or long after it, is
    // worth a look. A plate the AI read is shown for context only (it may be misread).
    private static List<ComparisonRow> Photo(PhotoExtraction ph, Claim claim, Func<string, string[], string> mark)
    {
        var rows = new List<ComparisonRow>();
        var area = ph.DamagedArea;
        rows.Add(new ComparisonRow("Damaged area", claim.Auto!.DamagedArea is null ? "Not recorded" : mark(claim.Auto!.DamagedArea, new[] { IntakeFieldIds.DamagedArea }), area,
            area is null ? ComparisonResult.Missing
            : claim.Auto!.DamagedArea is null ? ComparisonResult.Context
            : area == claim.Auto!.DamagedArea ? ComparisonResult.Match : ComparisonResult.Mismatch));

        var taken = DateTime.TryParseExact(ph.TakenAt ?? "", "yyyy-MM-dd'T'HH:mm", Us, DateTimeStyles.None, out var d) ? d : (DateTime?)null;
        var takenDay = taken is null ? (DateOnly?)null : DateOnly.FromDateTime(taken.Value);
        rows.Add(new ComparisonRow(PhotoTaken, mark(Day(claim.IncidentDate), new[] { IntakeFieldIds.IncidentDate }) + " (incident)",
            takenDay is null ? null : Day(takenDay.Value),
            takenDay is null ? ComparisonResult.Missing
            : takenDay < claim.IncidentDate || takenDay > claim.IncidentDate.AddDays(30) ? ComparisonResult.Mismatch
            : ComparisonResult.Match));

        // Where the camera's GPS says the photo was taken: the same town or ZIP as the claim's location.
        var place = string.Join(", ", new[] { ph.PlaceStreet, ph.PlaceCity, string.Join(" ", new[] { ph.PlaceState, ph.PlaceZip }.Where(v => v is not null)) }
            .Where(v => !string.IsNullOrWhiteSpace(v)));
        var location = claim.IncidentLocation;
        var samePlace = (ph.PlaceZip is not null && location.Contains(ph.PlaceZip, StringComparison.Ordinal))
            || (ph.PlaceCity is not null && location.Contains(ph.PlaceCity, StringComparison.OrdinalIgnoreCase));
        rows.Add(new ComparisonRow(PhotoPlace, mark(location, new[] { IntakeFieldIds.Street, IntakeFieldIds.City, IntakeFieldIds.Zip }),
            place.Length > 0 ? place : ph.Latitude is { } lat && ph.Longitude is { } lon ? $"{lat:0.0000}, {lon:0.0000}" : null,
            place.Length == 0 ? (ph.Latitude is null ? ComparisonResult.Missing : ComparisonResult.Context)
            : samePlace ? ComparisonResult.Match : ComparisonResult.Mismatch));

        if (ph.Plate is not null)
        {
            rows.Add(new ComparisonRow("Plate", claim.Auto!.Vehicle?.LicensePlate ?? "", ph.Plate,
                Normalize(ph.Plate) == Normalize(claim.Auto!.Vehicle?.LicensePlate ?? "") ? ComparisonResult.Match : ComparisonResult.Context));
        }
        return rows;
    }

    private static ComparisonRow DateRow(string label, Claim claim, string? documentDate, Func<string, string[], string> mark)
    {
        var date = DateOnly.TryParseExact(documentDate ?? "", "yyyy-MM-dd", Us, DateTimeStyles.None, out var d) ? d : (DateOnly?)null;
        return new ComparisonRow(label, mark(Day(claim.IncidentDate), new[] { IntakeFieldIds.IncidentDate }), date is null ? null : Day(date.Value),
            date is null ? ComparisonResult.Missing : date == claim.IncidentDate ? ComparisonResult.Match : ComparisonResult.Mismatch);
    }

    private static ComparisonRow VehicleRow(Claim claim, string? vin, string? plate)
    {
        var vehicle = claim.Auto!.Vehicle;
        if (vin is not null)
        {
            return new ComparisonRow("Vehicle (VIN)", vehicle?.VIN ?? "", vin,
                Normalize(vin) == Normalize(vehicle?.VIN ?? "") ? ComparisonResult.Match : ComparisonResult.Mismatch);
        }
        if (plate is not null)
        {
            return new ComparisonRow("Vehicle (plate)", vehicle?.LicensePlate ?? "", plate,
                Normalize(plate) == Normalize(vehicle?.LicensePlate ?? "") ? ComparisonResult.Match : ComparisonResult.Mismatch);
        }
        return new ComparisonRow("Vehicle", vehicle?.VIN ?? "", null, ComparisonResult.Missing);
    }

    // The intake details the customer answered or changed themselves (status FromCustomer).
    private static HashSet<string> AnsweredByCustomer(string? intakeJson)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(intakeJson)) return ids;
        try
        {
            using var document = JsonDocument.Parse(intakeJson);
            if (document.RootElement.TryGetProperty("fields", out var fields) && fields.ValueKind == JsonValueKind.Array)
            {
                foreach (var field in fields.EnumerateArray())
                {
                    if (field.TryGetProperty("status", out var status) && status.ValueKind == JsonValueKind.Number
                        && status.GetInt32() == (int)IntakeFieldStatus.FromCustomer && field.TryGetProperty("id", out var id))
                    {
                        ids.Add(id.GetString() ?? "");
                    }
                }
            }
        }
        catch (JsonException)
        {
        }
        return ids;
    }

    private static string Day(DateOnly date) => date.ToString("d MMM yyyy", Us);
    private static string Time(TimeOnly time) => time.ToString("h:mm tt", Us).ToLowerInvariant();
    private static string YesNo(bool value) => value ? "Yes" : "No";
    private static string Normalize(string value) => Regex.Replace(value, "[^A-Za-z0-9]", "").ToUpperInvariant();
}
