using System.Globalization;
using System.Text.RegularExpressions;
using ClaimSphere.Api.Models;

namespace ClaimSphere.Api.Services.Ai;

// Reads documents whose layout ClaimSphere knows (the repair estimates and police crash reports
// in sample-documents) with plain rules: labelled fields, section headings and the repair-line
// table, from the PDF's own text. No AI call, no cost, no rate limit, and the same answer every
// time. Returns null for anything that doesn't match, and the AI reads it instead.
public static class LayoutReading
{
    public const string Provider = "Layout rules";
    public const string Version = "layout-v1";

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    // Police report -------------------------------------------------------------------------

    private static readonly string[] PoliceSections =
    {
        "LOCATION", "CRASH TYPE", "VEHICLE 1", "VEHICLE 2 / OTHER PARTY", "INJURIES", "OTHER PROPERTY DAMAGED", "VEHICLE 1 TOWED", "NARRATIVE",
    };

    public static PoliceReportExtraction? ReadPoliceReport(string text)
    {
        if (!text.Contains("MOTOR VEHICLE CRASH REPORT", StringComparison.Ordinal))
        {
            return null;
        }

        var reportNumber = Match(text, @"Report no\.:\s*(\S+)");
        var date = Match(text, @"^Date:\s*(\d{4}-\d{2}-\d{2})", RegexOptions.Multiline);
        var time = Match(text, @"Time:\s*(\d{1,2}:\d{2})");
        if (reportNumber is null || date is null)
        {
            return null;
        }

        var sections = Sections(text, PoliceSections, stopAt: "Reporting officer:");
        var location = Join(sections.GetValueOrDefault("LOCATION"));
        var (street, city, state, zip) = SplitLocation(location);

        var vehicle = sections.GetValueOrDefault("VEHICLE 1") ?? new List<string>();
        var other = sections.GetValueOrDefault("VEHICLE 2 / OTHER PARTY") ?? new List<string>();
        var insurer = other.FirstOrDefault(l => l.StartsWith("Insurer:", StringComparison.Ordinal))?["Insurer:".Length..].Trim();
        var otherParty = Join(other.Where(l => !l.StartsWith("Insurer:", StringComparison.Ordinal)));

        var injuries = Join(sections.GetValueOrDefault("INJURIES"));
        var property = Join(sections.GetValueOrDefault("OTHER PROPERTY DAMAGED"));
        var towed = Join(sections.GetValueOrDefault("VEHICLE 1 TOWED"));

        return new PoliceReportExtraction(
            reportNumber, date, time is null ? null : TimeOnly.Parse(time, Inv).ToString("HH:mm", Inv),
            location, street, city, state, zip,
            Join(sections.GetValueOrDefault("CRASH TYPE")),
            Value(vehicle, "Driver/owner:"), Value(vehicle, "VIN:"), Value(vehicle, "Plate:"),
            otherParty, insurer is null or "Not known" ? null : insurer,
            injuries is null ? null : !IsNone(injuries), injuries is null || IsNone(injuries) ? null : injuries,
            property is null ? null : !IsNone(property), property is null || IsNone(property) ? null : property,
            towed?.StartsWith("Yes", StringComparison.OrdinalIgnoreCase) == true ? true : towed?.StartsWith("No", StringComparison.OrdinalIgnoreCase) == true ? false : null,
            Join(sections.GetValueOrDefault("NARRATIVE")),
            Match(text, @"Reporting officer:\s*(.+)$", RegexOptions.Multiline),
            new List<string>());
    }

    // "Route 1 & Plainfield Ave, Edison, NJ 08817" → street, city, state, ZIP. Anything else is
    // kept whole as the street (e.g. "Route 9 Freeway, Northbound").
    private static (string? Street, string? City, string? State, string? Zip) SplitLocation(string? location)
    {
        if (location is null)
        {
            return (null, null, null, null);
        }

        var m = Regex.Match(location, @"^(?<street>.+),\s*(?<city>[^,]+),\s*(?<state>[A-Z]{2})(?:\s+(?<zip>\d{5}))?$");
        return m.Success
            ? (m.Groups["street"].Value.Trim(), m.Groups["city"].Value.Trim(), m.Groups["state"].Value, m.Groups["zip"].Success ? m.Groups["zip"].Value : null)
            : (location, null, null, null);
    }

    private static bool IsNone(string value) => Regex.IsMatch(value, @"^(none|no)\b", RegexOptions.IgnoreCase);

    // Repair estimate (and supplement) --------------------------------------------------------

    private static readonly string[] EstimateSections = { "CUSTOMER", "VEHICLE", "DATE OF LOSS", "TYPE OF LOSS", "POINT OF IMPACT" };

    // The shop's line types, longest first, and the ClaimSphere category each maps to (null = Other).
    private static readonly (string Type, RepairCategory? Category)[] LineTypes =
    {
        ("Electronics / ADAS", RepairCategory.CalibrationElectronics), ("Safety systems", null), ("Electronics", RepairCategory.CalibrationElectronics),
        ("Maintenance", null), ("Structural", null), ("Refinish", RepairCategory.PaintRefinish), ("Lighting", RepairCategory.Lighting),
        ("Glass", RepairCategory.Glass), ("Body", RepairCategory.BodyExterior),
    };

    public static RepairEstimateExtraction? ReadEstimate(string text)
    {
        var number = Match(text, @"(?:Estimate|Supplement) no\.:\s*(\S+)");
        var tableStart = text.IndexOf("# Description Type Amount", StringComparison.Ordinal);
        if (number is null || tableStart < 0 || !Regex.IsMatch(text, @"^(REPAIR ESTIMATE|SUPPLEMENT \d+ TO ESTIMATE)", RegexOptions.Multiline))
        {
            return null;
        }

        var lines = ReadLines(text[tableStart..]);
        var total = Money(Match(text[tableStart..], @"^Total\s+(\$[\d,]+\.\d{2})", RegexOptions.Multiline));
        if (lines is null || lines.Count == 0 || total is null || Math.Abs(lines.Sum(l => l.Amount) - total.Value) > 0.01m)
        {
            return null; // unexpected table: let the AI read it
        }

        var sections = Sections(text[..tableStart], EstimateSections, stopAt: null);
        var customer = sections.GetValueOrDefault("CUSTOMER") ?? new List<string>();
        var vehicle = sections.GetValueOrDefault("VEHICLE") ?? new List<string>();
        var vehicleLine = Regex.Match(vehicle.FirstOrDefault() ?? "", @"^(?<year>\d{4})\s+(?<make>\S+)\s+(?<model>.+)$");
        var claim = Value(customer, "Insurance claim:");

        return new RepairEstimateExtraction(
            text.Split('\n')[0].Trim(), number, Match(text, @"^Date:\s*(\d{4}-\d{2}-\d{2})", RegexOptions.Multiline),
            customer.FirstOrDefault(), claim is null || claim.StartsWith("not", StringComparison.OrdinalIgnoreCase) ? null : claim,
            Value(customer, "Policy:"), Value(vehicle, "VIN:"),
            vehicleLine.Success ? int.Parse(vehicleLine.Groups["year"].Value, Inv) : null,
            vehicleLine.Success ? vehicleLine.Groups["make"].Value : null,
            vehicleLine.Success ? vehicleLine.Groups["model"].Value.Trim() : null,
            total, lines, new List<string>(),
            Join(sections.GetValueOrDefault("DATE OF LOSS")), Join(sections.GetValueOrDefault("TYPE OF LOSS")),
            Join(sections.GetValueOrDefault("POINT OF IMPACT")), Value(vehicle, "Plate:"));
    }

    // Rows start with their number; a long type can wrap onto the next line ("Electronics /" "ADAS $390.00").
    private static List<ExtractedRepairLine>? ReadLines(string table)
    {
        var rows = new List<string>();
        foreach (var raw in table.Split('\n').Skip(1))
        {
            var line = raw.Trim();
            if (line.StartsWith("Total", StringComparison.Ordinal)) break;
            if (line.Length == 0) continue;
            if (Regex.IsMatch(line, @"^\d+\s")) rows.Add(line);
            else if (rows.Count > 0) rows[^1] += " " + line;
            else return null;
        }

        var result = new List<ExtractedRepairLine>();
        foreach (var row in rows)
        {
            var m = Regex.Match(row, @"^\d+\s+(?<rest>.+?)\s+(?<amount>\$[\d,]+\.\d{2})$");
            if (!m.Success) return null;
            var rest = m.Groups["rest"].Value;
            var type = LineTypes.FirstOrDefault(t => rest.EndsWith(" " + t.Type, StringComparison.Ordinal));
            if (type.Type is null) return null;
            result.Add(new ExtractedRepairLine(rest[..^(type.Type.Length + 1)].Trim(), type.Category, Money(m.Groups["amount"].Value)!.Value));
        }
        return result;
    }

    // Shared --------------------------------------------------------------------------------

    // Lines under each known heading (a heading is a line on its own), until the next heading.
    private static Dictionary<string, List<string>> Sections(string text, string[] headings, string? stopAt)
    {
        var result = new Dictionary<string, List<string>>();
        List<string>? current = null;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (stopAt is not null && line.StartsWith(stopAt, StringComparison.Ordinal)) break;
            if (headings.Contains(line))
            {
                current = result[line] = new List<string>();
                continue;
            }
            if (line.Length > 0) current?.Add(line);
        }
        return result;
    }

    private static string? Value(List<string> lines, string label) =>
        lines.FirstOrDefault(l => l.StartsWith(label, StringComparison.Ordinal)) is { } line && line[label.Length..].Trim() is { Length: > 0 } v ? v : null;

    private static string? Join(IEnumerable<string>? lines) =>
        lines is null ? null : string.Join(" ", lines).Trim() is { Length: > 0 } joined ? joined : null;

    private static string? Match(string text, string pattern, RegexOptions options = RegexOptions.None) =>
        Regex.Match(text, pattern, options) is { Success: true } m ? m.Groups[1].Value.Trim() : null;

    private static decimal? Money(string? value) =>
        value is not null && decimal.TryParse(value.Replace("$", "").Replace(",", ""), NumberStyles.Number, Inv, out var amount) ? amount : null;
}
