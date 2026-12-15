using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ClaimSphere.Api.Services.Ai;

// What the AI read from a police crash report, after ClaimSphere validated it. Values the report
// does not show stay null. Used to pre-fill a claim the customer then checks; it decides nothing.
public record PoliceReportExtraction(
    string? ReportNumber,
    string? Date,          // yyyy-MM-dd
    string? Time,          // HH:mm, 24-hour
    string? LocationText,  // the location exactly as printed
    string? Street,
    string? City,
    string? State,         // two-letter code
    string? Zip,           // five digits
    string? CrashType,
    string? DriverName,
    string? Vin,
    string? Plate,
    string? OtherParty,
    string? OtherInsurer,
    bool? Injuries,
    string? InjuryDetails,
    bool? OtherPropertyDamaged,
    string? OtherPropertyDetails,
    bool? Towed,
    string? Narrative,
    string? Officer,
    List<string> Warnings);

public static class PoliceReportPrompt
{
    public const string Version = "police-report-v1";

    public const string System =
        "You read police motor vehicle crash reports. Extract only what is printed; use null for anything not shown and never invent values. " +
        "Vehicle 1 is the reporting customer's vehicle. Give the date as yyyy-MM-dd and the time as HH:mm (24-hour). " +
        "Copy the location exactly as printed into locationText, then split it: street (the road, intersection or place), city, " +
        "state (two-letter code) and zip (five digits); use null for any part that is not printed. " +
        "city is the town or municipality named in the location, also for a highway location without a street address. " +
        "injuries, otherPropertyDamaged and towed are true, false or null; towed refers to Vehicle 1. " +
        "otherParty is a short description of the other vehicle or driver; otherInsurer is their insurance company. " +
        "narrative is the officer's narrative as printed. " +
        "Respond with JSON only, in this shape: {\"reportNumber\":null,\"date\":null,\"time\":null,\"locationText\":null,\"street\":null," +
        "\"city\":null,\"state\":null,\"zip\":null,\"crashType\":null,\"driverName\":null,\"vin\":null,\"plate\":null,\"otherParty\":null," +
        "\"otherInsurer\":null,\"injuries\":null,\"injuryDetails\":null,\"otherPropertyDamaged\":null,\"otherPropertyDetails\":null," +
        "\"towed\":null,\"narrative\":null,\"officer\":null}. Use exactly these keys and add no others.";

    private static readonly string[] TextKeys =
    {
        "reportNumber", "date", "time", "locationText", "street", "city", "state", "zip", "crashType", "driverName", "vin", "plate",
        "otherParty", "otherInsurer", "injuryDetails", "otherPropertyDetails", "narrative", "officer",
    };

    private static readonly string[] FlagKeys = { "injuries", "otherPropertyDamaged", "towed" };

    // The exact answer shape. Providers that support JSON schema keep the model to these fields.
    public static readonly object Schema = new
    {
        type = "object",
        additionalProperties = false,
        required = TextKeys.Concat(FlagKeys).ToArray(),
        properties = TextKeys.ToDictionary(k => k, _ => (object)new { type = new[] { "string", "null" } })
            .Concat(FlagKeys.ToDictionary(k => k, _ => (object)new { type = new[] { "boolean", "null" } }))
            .ToDictionary(p => p.Key, p => p.Value),
    };
}

// Reads the AI's JSON answer into a PoliceReportExtraction. Model output is untrusted: values are
// normalised (dates, times, state, ZIP), impossible ones dropped, and each drop becomes a warning.
public static class PoliceReportParser
{
    private static readonly string[] DateFormats =
    {
        "yyyy-MM-dd", "yyyy-M-d", "MM/dd/yyyy", "M/d/yyyy", "d MMM yyyy", "dd MMM yyyy", "MMM d, yyyy", "MMMM d, yyyy", "d MMMM yyyy",
    };

    private static readonly string[] TimeFormats = { "HH:mm", "H:mm", "h:mm tt", "h:mmtt", "hh:mm tt", "HHmm" };

    public static PoliceReportExtraction? Parse(string json)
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
            var date = Normalize(Text(root, "date"), NormalizeDate, "The report date could not be read.", warnings);
            var time = Normalize(Text(root, "time"), NormalizeTime, "The report time could not be read.", warnings);
            var state = Normalize(Text(root, "state"), NormalizeState, "The state in the location could not be read.", warnings);
            var zip = Normalize(Text(root, "zip"), NormalizeZip, "The ZIP code in the location could not be read.", warnings);

            var result = new PoliceReportExtraction(
                Text(root, "reportNumber"), date, time, Text(root, "locationText", 300), Text(root, "street"), Text(root, "city"),
                state, zip, Text(root, "crashType"), Text(root, "driverName"), Text(root, "vin"), Text(root, "plate"),
                Text(root, "otherParty", 300), Text(root, "otherInsurer"), Flag(root, "injuries"), Text(root, "injuryDetails", 300),
                Flag(root, "otherPropertyDamaged"), Text(root, "otherPropertyDetails", 300), Flag(root, "towed"),
                Text(root, "narrative", 2000), Text(root, "officer"), warnings);

            // An answer with none of the key facts is not a reading of a crash report.
            if (result.ReportNumber is null && result.Date is null && result.LocationText is null && result.Narrative is null)
            {
                return null;
            }

            return result;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? Normalize(string? value, Func<string, string?> normalize, string warning, List<string> warnings)
    {
        if (value is null)
        {
            return null;
        }

        var normalized = normalize(value);
        if (normalized is null)
        {
            warnings.Add(warning);
        }

        return normalized;
    }

    private static string? NormalizeDate(string value) =>
        DateOnly.TryParseExact(value.Trim(), DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var date)
            ? date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            : null;

    private static string? NormalizeTime(string value)
    {
        var cleaned = Regex.Replace(value.Trim().ToUpperInvariant(), @"\s*([AP])\.?M\.?$", " $1M");
        return TimeOnly.TryParseExact(cleaned, TimeFormats, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var time)
            ? time.ToString("HH:mm", CultureInfo.InvariantCulture)
            : null;
    }

    private static string? NormalizeState(string value)
    {
        var letters = value.Trim().ToUpperInvariant();
        return Regex.IsMatch(letters, "^[A-Z]{2}$") ? letters : null;
    }

    // "08817" or "08817-1234" → "08817".
    private static string? NormalizeZip(string value)
    {
        var match = Regex.Match(value.Trim(), @"^(\d{5})(-\d{4})?$");
        return match.Success ? match.Groups[1].Value : null;
    }

    private static string? Text(JsonElement element, string name, int max = 200) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            && !string.IsNullOrWhiteSpace(value.GetString()) && !string.Equals(value.GetString()!.Trim(), "null", StringComparison.OrdinalIgnoreCase)
            ? Truncate(value.GetString()!.Trim(), max)
            : null;

    // Accepts true/false, or "yes"/"no"/"true"/"false" from a model that answered in text.
    private static bool? Flag(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var value))
        {
            return null;
        }

        return value.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.String => value.GetString()?.Trim().ToLowerInvariant() switch
            {
                "yes" or "true" or "y" => true,
                "no" or "false" or "n" or "none" => false,
                _ => null,
            },
            _ => null,
        };
    }

    private static string Truncate(string value, int max) => value.Length > max ? value[..max] : value;
}
