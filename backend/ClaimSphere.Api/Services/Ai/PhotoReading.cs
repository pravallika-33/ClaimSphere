using System.Text.Json;
using ClaimSphere.Api.Services.Intake;

namespace ClaimSphere.Api.Services.Ai;

// What was read from one damage photo: what the AI saw (area, plate) plus the camera's own data
// (when and where it was taken, and the nearest address). Date, time and place are suggestions
// the customer confirms, never verified facts: camera clocks and GPS can be wrong or missing.
public record PhotoExtraction(
    bool? ShowsVehicleDamage,
    string? DamagedArea,          // one of IntakeDraftBuilder.DamagedAreas
    string? DamageDescription,
    string? Plate,
    string? TakenAt,              // yyyy-MM-ddTHH:mm, camera local time
    double? Latitude,
    double? Longitude,
    string? PlaceStreet,
    string? PlaceCity,
    string? PlaceState,           // two-letter code
    string? PlaceZip,
    List<string> Warnings,
    string? DamageKind = null);   // one of PhotoPrompt.DamageKinds: what the damage looks like

public static class PhotoPrompt
{
    public const string Version = "photo-v2";

    // What the damage looks like, for the evidence check's "what happened".
    public static readonly string[] DamageKinds = { "Hail", "Impact", "Break-in", "Vandalism", "Other" };

    public const string System =
        "You look at one photo sent with a car insurance claim. Report only what is visible; never guess. " +
        "showsVehicleDamage is true when the photo shows damage to a vehicle, false when it doesn't, null if unclear. " +
        "damagedArea is where the damage is: Front, Rear, Left side, Right side, Hood and roof, Glass or Other; null if no damage is visible. " +
        "damageDescription is a few words, e.g. \"dented rear bumper\". " +
        "plate is the license plate text only if it is clearly readable, otherwise null. " +
        "damageKind is what the damage looks like: Hail (many small dents spread over the hood, roof or trunk), Impact (one area crushed, " +
        "scraped or pushed in, as from hitting something), Break-in (broken window or lock, missing parts), Vandalism (scratched or keyed " +
        "paint, graffiti, slashed tires) or Other; null if no damage is visible. " +
        "Respond with JSON only, in this shape: {\"showsVehicleDamage\":null,\"damagedArea\":null,\"damageDescription\":null,\"plate\":null,\"damageKind\":null}. " +
        "Use exactly these keys and add no others.";

    public static readonly object Schema = new
    {
        type = "object",
        additionalProperties = false,
        required = new[] { "showsVehicleDamage", "damagedArea", "damageDescription", "plate", "damageKind" },
        properties = new Dictionary<string, object>
        {
            ["showsVehicleDamage"] = new { type = new[] { "boolean", "null" } },
            ["damagedArea"] = new { type = new[] { "string", "null" } },
            ["damageDescription"] = new { type = new[] { "string", "null" } },
            ["plate"] = new { type = new[] { "string", "null" } },
            ["damageKind"] = new { type = new[] { "string", "null" } },
        },
    };
}

public static class PhotoParser
{
    // What the AI saw. Null for an answer that isn't JSON with the expected keys.
    public static (bool? ShowsDamage, string? Area, string? Description, string? Plate, string? Kind)? Parse(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !(root.TryGetProperty("showsVehicleDamage", out _) || root.TryGetProperty("damagedArea", out _)))
            {
                return null;
            }

            bool? shows = root.TryGetProperty("showsVehicleDamage", out var s) && s.ValueKind is JsonValueKind.True or JsonValueKind.False
                ? s.GetBoolean()
                : null;
            var area = IntakeDraftBuilder.MapDamagedArea(Text(root, "damagedArea"));
            var plate = Text(root, "plate");
            var kind = Text(root, "damageKind") is { } k ? PhotoPrompt.DamageKinds.FirstOrDefault(d => d.Equals(k, StringComparison.OrdinalIgnoreCase)) : null;
            return (shows, area, Text(root, "damageDescription"), plate is { Length: >= 2 and <= 12 } ? plate.ToUpperInvariant() : null, kind);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            && !string.IsNullOrWhiteSpace(value.GetString()) && !string.Equals(value.GetString()!.Trim(), "null", StringComparison.OrdinalIgnoreCase)
            ? (value.GetString()!.Trim() is var t && t.Length > 120 ? t[..120] : value.GetString()!.Trim())
            : null;
}
