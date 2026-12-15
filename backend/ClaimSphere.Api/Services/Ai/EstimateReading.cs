using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ClaimSphere.Api.Models;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;

namespace ClaimSphere.Api.Services.Ai;

// What the AI read from a repair estimate, after ClaimSphere validated it. Values the estimate
// does not show stay null; nothing here decides coverage, support or money.
public record RepairEstimateExtraction(
    string? ShopName,
    string? EstimateNumber,
    string? EstimateDate,
    string? CustomerName,
    string? ClaimNumber,
    string? PolicyNumber,
    string? Vin,
    int? VehicleYear,
    string? VehicleMake,
    string? VehicleModel,
    decimal? Total,
    List<ExtractedRepairLine> Lines,
    List<string> Warnings,
    string? DateOfLoss = null,     // yyyy-MM-dd
    string? TypeOfLoss = null,
    string? PointOfImpact = null,
    string? Plate = null);

// One repair line as printed, with the AI's suggested ClaimSphere category (null = "Other").
public record ExtractedRepairLine(string Description, RepairCategory? Category, decimal Amount);

// Turns a stored estimate file into what the AI is sent: the PDF's own text (cheaper and more
// accurate than a picture), or the image itself for a photographed estimate.
public static class EstimateContent
{
    public const int MinimumReadableCharacters = 40;

    public static bool IsImage(string fileName) =>
        Path.GetExtension(fileName).ToLowerInvariant() is ".jpg" or ".jpeg" or ".png";

    // Null when the PDF has no usable text layer (e.g. a scanned page) or cannot be read.
    public static string? ExtractPdfText(byte[] pdf)
    {
        try
        {
            using var document = PdfDocument.Open(pdf);
            var text = new StringBuilder();
            foreach (var page in document.GetPages())
            {
                text.AppendLine(ContentOrderTextExtractor.GetText(page));
            }

            // Compatibility normalization turns typographic ligatures ("ﬁ") back into letters.
            var result = text.ToString().Normalize(NormalizationForm.FormKC).Trim();
            return result.Length >= MinimumReadableCharacters ? result : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    public static string ImageDataUrl(byte[] image, string fileName) =>
        $"data:{(Path.GetExtension(fileName).Equals(".png", StringComparison.OrdinalIgnoreCase) ? "image/png" : "image/jpeg")};base64,{Convert.ToBase64String(image)}";
}

// Reads the AI's JSON answer into a RepairEstimateExtraction. Model output is untrusted: types
// are coerced carefully, impossible values dropped, and anything suspicious becomes a warning.
public static class EstimateExtractionParser
{
    private const int MaxLines = 60;

    private static readonly Regex SummaryRow = new(
        @"^\s*(grand\s+|estimate\s+|sub\s*-?\s*)?total(\s+(amount|due|estimate))?\s*:?\s*$|^\s*(sales\s+)?tax\s*:?\s*$|^\s*deductible\s*:?\s*$",
        RegexOptions.IgnoreCase);

    public static RepairEstimateExtraction? Parse(string json)
    {
        var result = ParseComplete(json);
        if (result is not null)
        {
            return result;
        }

        // A model that keeps adding fields can be cut off after it already finished the lines.
        // Keep everything up to the end of the lines array and close the object there.
        var salvaged = UpToLinesArray(json);
        var partial = salvaged is null ? null : ParseComplete(salvaged);
        return partial is null
            ? null
            : partial with { Warnings = partial.Warnings.Append("The AI's answer was cut off after the repair lines; the rest was ignored.").ToList() };
    }

    private static string? UpToLinesArray(string json)
    {
        var start = json.IndexOf("\"lines\"", StringComparison.Ordinal);
        var open = start < 0 ? -1 : json.IndexOf('[', start);
        if (open < 0)
        {
            return null;
        }

        var depth = 0;
        var inString = false;
        for (var i = open; i < json.Length; i++)
        {
            var c = json[i];
            if (inString)
            {
                if (c == '\\') i++;
                else if (c == '"') inString = false;
                continue;
            }
            if (c == '"') inString = true;
            else if (c == '[') depth++;
            else if (c == ']' && --depth == 0) return json[..(i + 1)] + "}";
        }

        return null;
    }

    private static RepairEstimateExtraction? ParseComplete(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            var warnings = new List<string>();
            var lines = new List<ExtractedRepairLine>();
            if (root.TryGetProperty("lines", out var lineArray) && lineArray.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in lineArray.EnumerateArray().Take(MaxLines))
                {
                    var description = Text(item, "description");
                    var amount = Money(item, "amount");
                    if (description is null || amount is null || amount < 0)
                    {
                        warnings.Add("A line without a readable description or amount was left out.");
                        continue;
                    }

                    // A summary row the model listed as a line would double the total.
                    if (SummaryRow.IsMatch(description))
                    {
                        continue;
                    }

                    lines.Add(new ExtractedRepairLine(Truncate(description, 200), Category(Text(item, "category")), amount.Value));
                }
            }

            var total = Money(root, "total");
            if (lines.Count == 0)
            {
                warnings.Add("No repair lines were found.");
            }
            else if (total is not null && Math.Abs(lines.Sum(l => l.Amount) - total.Value) > 1m)
            {
                warnings.Add($"The lines add up to {lines.Sum(l => l.Amount):0.00}, not the estimate total {total:0.00}.");
            }

            var dateOfLoss = DateOfLoss(root, warnings);
            return new RepairEstimateExtraction(
                Text(root, "shopName"), Text(root, "estimateNumber"), Text(root, "estimateDate"),
                Text(root, "customerName"), Text(root, "claimNumber"), Text(root, "policyNumber"),
                Text(root, "vin"), Year(root), Text(root, "vehicleMake"), Text(root, "vehicleModel"),
                total, lines, warnings.Distinct().ToList(),
                dateOfLoss, Text(root, "typeOfLoss"), Text(root, "pointOfImpact"), Text(root, "plate"));
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            && !string.IsNullOrWhiteSpace(value.GetString()) && !string.Equals(value.GetString()!.Trim(), "null", StringComparison.OrdinalIgnoreCase)
            ? Truncate(value.GetString()!.Trim(), 200)
            : null;

    // Accepts 3200, 3200.5 or "$3,200.00". Always comes back with exactly two decimals (3200.00), whoever wrote the
    // number: the layout rules, an AI or the Python reader (which writes 3200.0).
    private static decimal? Money(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var value))
        {
            return null;
        }

        if (value.ValueKind == JsonValueKind.Number && value.TryGetDecimal(out var number))
        {
            return Cents(number);
        }

        if (value.ValueKind == JsonValueKind.String)
        {
            var cleaned = Regex.Replace(value.GetString() ?? "", @"[^\d.\-]", "");
            if (decimal.TryParse(cleaned, NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed))
            {
                return Cents(parsed);
            }
        }

        return null;
    }

    // Rounded to cents and written with exactly two decimals (1850 and 1850.0 become 1850.00).
    private static decimal Cents(decimal value) => Math.Round(value * 1.00m, 2);

    // Normalised to yyyy-MM-dd; an unreadable date is dropped with a warning.
    private static string? DateOfLoss(JsonElement root, List<string> warnings)
    {
        var text = Text(root, "dateOfLoss");
        if (text is null)
        {
            return null;
        }

        if (DateOnly.TryParseExact(text, new[] { "yyyy-MM-dd", "MM/dd/yyyy", "M/d/yyyy", "d MMM yyyy", "MMM d, yyyy" },
                CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var date))
        {
            return date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        warnings.Add("The date of loss could not be read.");
        return null;
    }

    private static int? Year(JsonElement root)
    {
        if (!root.TryGetProperty("vehicleYear", out var value))
        {
            return null;
        }

        var year = value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var n) ? n
            : value.ValueKind == JsonValueKind.String && int.TryParse(value.GetString(), out var s) ? s
            : (int?)null;
        return year is >= 1950 and <= 2100 ? year : null;
    }

    // The AI suggests one of the five ClaimSphere categories; anything else counts as "Other".
    private static RepairCategory? Category(string? value) =>
        value is not null && Enum.TryParse<RepairCategory>(value.Replace(" ", "").Replace("/", ""), ignoreCase: true, out var category)
            && Enum.IsDefined(category)
            ? category
            : null;

    private static string Truncate(string value, int max) => value.Length > max ? value[..max] : value;
}

// One row of the "Does it match this claim?" table.
public record ComparisonRow(string Field, string? ClaimSphereValue, string? EstimateValue, ComparisonResult Result);

// ClaimSphere's own deterministic comparison of what the estimate says with its records
// (AI design §2). A mismatch is a flag for the adjuster, never an automatic decision.
public static class EstimateComparison
{
    private static readonly CultureInfo Us = CultureInfo.GetCultureInfo("en-US");

    public static List<ComparisonRow> Compare(RepairEstimateExtraction extraction, Claim claim, Customer customer, Vehicle vehicle, Policy policy)
    {
        var rows = new List<ComparisonRow>
        {
            Row("Customer", $"{customer.FirstName} {customer.LastName}", extraction.CustomerName, SameName),
            Row("VIN", vehicle.VIN, extraction.Vin, (a, b) => Normalize(a) == Normalize(b)),
            VehicleRow(extraction, vehicle),
            // A document made before Phase 1 renumbering shows the old number (CLM-1009, POL-1005): still a match.
            Row("Claim number", claim.ClaimNumber, extraction.ClaimNumber, (_, b) => SameNumber(b, claim.ClaimNumber, claim.LegacyClaimNumber)),
        };

        if (extraction.PolicyNumber is not null)
        {
            rows.Add(Row("Policy number", policy.PolicyNumber, extraction.PolicyNumber, (_, b) => SameNumber(b, policy.PolicyNumber, policy.LegacyPolicyNumber)));
        }

        rows.Add(new ComparisonRow("Estimate total", claim.EstimatedLossAmount is { } loss ? $"Reported loss {loss.ToString("C0", Us)}" : "Reported loss not known yet",
            extraction.Total?.ToString("C0", Us), ComparisonResult.Context));
        return rows;
    }

    private static ComparisonRow Row(string field, string claimValue, string? estimateValue, Func<string, string, bool> equal) =>
        new(field, claimValue, estimateValue,
            estimateValue is null ? ComparisonResult.Missing
            : equal(claimValue, estimateValue) ? ComparisonResult.Match
            : ComparisonResult.Mismatch);

    // Year, make and model must all agree when the estimate shows them.
    private static ComparisonRow VehicleRow(RepairEstimateExtraction extraction, Vehicle vehicle)
    {
        var shown = string.Join(" ", new object?[] { extraction.VehicleYear, extraction.VehicleMake, extraction.VehicleModel }
            .Where(v => v is not null)).Trim();
        if (shown.Length == 0)
        {
            return new ComparisonRow("Vehicle", vehicle.DisplayName, null, ComparisonResult.Missing);
        }

        var matches = (extraction.VehicleYear is null || extraction.VehicleYear == vehicle.Year)
            && (extraction.VehicleMake is null || Normalize(vehicle.Make).Contains(Normalize(extraction.VehicleMake)) || Normalize(extraction.VehicleMake).Contains(Normalize(vehicle.Make)))
            && (extraction.VehicleModel is null || Normalize(vehicle.Model) == Normalize(extraction.VehicleModel));
        return new ComparisonRow("Vehicle", vehicle.DisplayName, shown, matches ? ComparisonResult.Match : ComparisonResult.Mismatch);
    }

    private static bool SameName(string a, string b) =>
        string.Equals(Regex.Replace(a, @"\s+", " ").Trim(), Regex.Replace(b, @"\s+", " ").Trim(), StringComparison.OrdinalIgnoreCase);

    // Letters and digits only, upper case: "5ux-cs25x9..." and "5UXCS25X9..." compare equal.
    private static string Normalize(string value) => Regex.Replace(value, "[^A-Za-z0-9]", "").ToUpperInvariant();

    private static bool SameNumber(string shown, string number, string? legacyNumber) =>
        Normalize(shown) == Normalize(number) || (legacyNumber is not null && Normalize(shown) == Normalize(legacyNumber));
}
