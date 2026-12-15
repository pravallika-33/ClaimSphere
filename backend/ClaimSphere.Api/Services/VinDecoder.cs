using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using ClaimSphere.Api.Models;

namespace ClaimSphere.Api.Services;

// VIN rules (C2): 17 characters, no I, O or Q, and the 9th character is a check digit worked out
// from the others (the North American standard), which catches most typos.
public static class VinRules
{
    private const string Letters = "ABCDEFGHJKLMNPRSTUVWXYZ";
    private static readonly int[] LetterValues = { 1, 2, 3, 4, 5, 6, 7, 8, 1, 2, 3, 4, 5, 7, 9, 2, 3, 4, 5, 6, 7, 8, 9 };
    private static readonly int[] Weights = { 8, 7, 6, 5, 4, 3, 2, 10, 0, 9, 8, 7, 6, 5, 4, 3, 2 };

    public static string Normalize(string? vin) => Regex.Replace(vin ?? "", @"\s|-", "").ToUpperInvariant();

    public static bool IsWellFormed(string vin) => Regex.IsMatch(vin, "^[A-HJ-NPR-Z0-9]{17}$");

    public static bool CheckDigitIsRight(string vin) => IsWellFormed(vin) && vin[8] == CheckDigit(vin);

    // The check digit a well-formed VIN should have in 9th place (whatever is there now).
    public static char CheckDigit(string vin)
    {
        var sum = 0;
        for (var i = 0; i < 17; i++)
        {
            var c = vin[i];
            sum += (char.IsDigit(c) ? c - '0' : LetterValues[Letters.IndexOf(c)]) * Weights[i];
        }
        return sum % 11 == 10 ? 'X' : (char)('0' + sum % 11);
    }
}

// What a VIN says about the car. Null fields = the decoder didn't know.
public record DecodedVin(int? Year, string? Make, string? Model, string? BodyType, string? Fuel, VehicleClass VehicleClass);

public interface IVinDecoder
{
    Task<DecodedVin?> DecodeAsync(string vin, CancellationToken cancellationToken = default);
}

// The US government's free VIN decoder (NHTSA vPIC). Only the VIN is sent.
public class NhtsaVinDecoder : IVinDecoder
{
    private static readonly string[] LuxuryMakes =
    {
        "Acura", "Alfa Romeo", "Aston Martin", "Audi", "Bentley", "BMW", "Cadillac", "Ferrari", "Genesis", "Infiniti", "Jaguar",
        "Lamborghini", "Land Rover", "Lexus", "Lincoln", "Maserati", "Mercedes-Benz", "Porsche", "Rolls-Royce", "Volvo",
    };

    private readonly HttpClient _httpClient;

    public NhtsaVinDecoder(HttpClient httpClient)
    {
        _httpClient = httpClient;
    }

    public async Task<DecodedVin?> DecodeAsync(string vin, CancellationToken cancellationToken = default)
    {
        try
        {
            using var response = await _httpClient.GetAsync($"https://vpic.nhtsa.dot.gov/api/vehicles/DecodeVinValues/{Uri.EscapeDataString(vin)}?format=json", cancellationToken);
            if (!response.IsSuccessStatusCode) return null;
            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
            if (!document.RootElement.TryGetProperty("Results", out var results) || results.GetArrayLength() == 0) return null;
            var r = results[0];
            string? Get(string name) => r.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(v.GetString()) ? v.GetString()!.Trim() : null;

            var make = Get("Make") is { } m ? Title(m) : null;
            var model = Get("Model");
            if (make is null || model is null) return null;
            var fuel = Get("FuelTypePrimary");
            var electric = (fuel?.Contains("Electric", StringComparison.OrdinalIgnoreCase) ?? false)
                && (Get("ElectrificationLevel")?.Contains("BEV", StringComparison.OrdinalIgnoreCase) ?? fuel!.Equals("Electric", StringComparison.OrdinalIgnoreCase));
            var vehicleClass = electric ? VehicleClass.EV
                : LuxuryMakes.Any(l => l.Equals(make, StringComparison.OrdinalIgnoreCase)) ? VehicleClass.Luxury
                : VehicleClass.Standard;
            var body = Get("BodyClass") is { } b ? Regex.Replace(b, @"\s*\[.*?\]", "").Split('/').First().Trim() : null;
            return new DecodedVin(int.TryParse(Get("ModelYear"), out var y) ? y : null, make, model, body,
                Get("ElectrificationLevel") ?? fuel, vehicleClass);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    // "TOYOTA" → "Toyota", "MERCEDES-BENZ" → "Mercedes-Benz", "BMW" stays.
    private static string Title(string make) =>
        make.Length <= 3 ? make.ToUpperInvariant() : CultureInfo.GetCultureInfo("en-US").TextInfo.ToTitleCase(make.ToLowerInvariant());
}
