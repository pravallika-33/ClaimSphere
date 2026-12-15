using System.Globalization;
using System.Text.Json;

namespace ClaimSphere.Api.Services;

// The weather recorded at a place on one day (B1 weather check). Public data the customer can't
// change: a storm supports a weather claim, a calm dry day doesn't.
public interface IWeatherHistory
{
    Task<WeatherDay?> GetDayAsync(double latitude, double longitude, DateOnly date, CancellationToken cancellationToken = default);
}

public record WeatherDay(
    DateOnly Date,
    bool Thunderstorm,
    bool HailReported,          // a thunderstorm the weather model codes "with hail"
    double MaxGustKmh,
    double PrecipitationMm,
    double SnowfallCm,
    string? StormHours)         // e.g. "2–5 pm"
{
    // Thunder, damaging gusts, a downpour or snow: weather that can damage a parked car.
    public bool Storm => Thunderstorm || MaxGustKmh >= 60 || PrecipitationMm >= 25 || SnowfallCm >= 5;

    public string Summary()
    {
        var gust = $"gusts up to {MaxGustKmh:0} km/h";
        if (HailReported) return $"Thunderstorm with hail{When()}, {gust}";
        if (Thunderstorm) return $"Thunderstorm{When()}, {PrecipitationMm:0} mm of rain, {gust}";
        if (SnowfallCm >= 5) return $"Snowstorm, {SnowfallCm:0} cm of snow, {gust}";
        if (Storm) return $"Stormy: {PrecipitationMm:0} mm of rain, {gust}";
        return PrecipitationMm >= 1 ? $"No storm recorded: light rain ({PrecipitationMm:0} mm), {gust}" : $"No storm recorded: dry, {gust}";
    }

    private string When() => StormHours is null ? "" : $" ({StormHours})";
}

// Open-Meteo (open-meteo.com): free, keyless weather history. Only a position and a date are
// sent, never anything about the customer. Recent days come from the forecast service (which
// keeps about three months), older ones from the archive.
public class OpenMeteoWeatherHistory : IWeatherHistory
{
    private static readonly CultureInfo Us = CultureInfo.GetCultureInfo("en-US");
    private readonly HttpClient _httpClient;

    public OpenMeteoWeatherHistory(HttpClient httpClient)
    {
        _httpClient = httpClient;
    }

    public async Task<WeatherDay?> GetDayAsync(double latitude, double longitude, DateOnly date, CancellationToken cancellationToken = default)
    {
        var host = DateOnly.FromDateTime(DateTime.UtcNow).DayNumber - date.DayNumber > 80
            ? "https://archive-api.open-meteo.com/v1/archive" : "https://api.open-meteo.com/v1/forecast";
        var day = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var url = FormattableString.Invariant(
            $"{host}?latitude={latitude:0.####}&longitude={longitude:0.####}&start_date={day}&end_date={day}") +
            "&hourly=weather_code,precipitation,wind_gusts_10m,snowfall&timezone=auto";
        try
        {
            using var response = await _httpClient.GetAsync(url, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }
            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
            return Parse(document.RootElement, date);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    public static WeatherDay? Parse(JsonElement root, DateOnly date)
    {
        if (!root.TryGetProperty("hourly", out var hourly)) return null;
        double[] Series(string name) => hourly.TryGetProperty(name, out var values)
            ? values.EnumerateArray().Select(v => v.ValueKind == JsonValueKind.Number ? v.GetDouble() : 0).ToArray()
            : Array.Empty<double>();

        var codes = Series("weather_code");
        if (codes.Length == 0) return null;
        var gusts = Series("wind_gusts_10m");
        var rain = Series("precipitation");
        var snow = Series("snowfall");

        var stormHours = Enumerable.Range(0, codes.Length).Where(h => codes[h] >= 95).ToList();
        string? hours = stormHours.Count == 0 ? null
            : $"{Hour(stormHours[0])}–{Hour(stormHours[^1] + 1)}";
        return new WeatherDay(date, stormHours.Count > 0, codes.Any(c => c is 96 or 99),
            gusts.DefaultIfEmpty(0).Max(), rain.Sum(), snow.Sum(), hours);
    }

    private static string Hour(int hour) =>
        new TimeOnly(hour % 24, 0).ToString("h tt", Us).ToLowerInvariant().Replace(":00", "");
}
