using System.Text.Json;

namespace ClaimSphere.Api.Services;

// Thin proxy over Photon (photon.komoot.io), a free, keyless, OpenStreetMap-based geocoder
// built specifically for autocomplete/search-as-you-type. Kept server-side (rather than
// called directly from the browser) so the external dependency lives in one place and the
// frontend doesn't need to know about it. Not Nominatim: Nominatim's usage policy explicitly
// forbids autocomplete-style usage.
// The address nearest a GPS position (from a photo's camera data). Null when unknown.
public interface IReverseGeocoder
{
    Task<AddressSuggestion?> ReverseAsync(double latitude, double longitude, CancellationToken cancellationToken = default);
}

// Where a typed place is, for the weather check. Null when it can't be found.
public interface IPlaceLocator
{
    Task<PlaceLocation?> LocateAsync(string query, CancellationToken cancellationToken = default);
}

public record PlaceLocation(double Latitude, double Longitude, string Label);

// Whether a business (e.g. a repair shop) by this name is on the map. Null when the lookup failed.
public interface IBusinessFinder
{
    Task<bool?> ExistsAsync(string name, CancellationToken cancellationToken = default);
}

public class AddressLookupService : IReverseGeocoder, IPlaceLocator, IBusinessFinder
{
    // Searches lean towards New Jersey, where ClaimSphere's customers are, and stay in the US.
    private const string Bias = "lat=40.3&lon=-74.5";

    private readonly HttpClient _httpClient;

    public AddressLookupService(HttpClient httpClient)
    {
        _httpClient = httpClient;
        _httpClient.BaseAddress = new Uri("https://photon.komoot.io/");
    }

    public async Task<List<AddressSuggestion>> SearchAsync(string query)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return new List<AddressSuggestion>();
        }

        try
        {
            var url = $"api/?q={Uri.EscapeDataString(query)}&limit=5&lang=en";
            using var response = await _httpClient.GetAsync(url);
            if (!response.IsSuccessStatusCode)
            {
                return new List<AddressSuggestion>();
            }

            await using var stream = await response.Content.ReadAsStreamAsync();
            using var document = await JsonDocument.ParseAsync(stream);
            return Parse(document);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            return new List<AddressSuggestion>(); // the customer types the address instead
        }
    }

    public async Task<AddressSuggestion?> ReverseAsync(double latitude, double longitude, CancellationToken cancellationToken = default)
    {
        try
        {
            var url = FormattableString.Invariant($"reverse?lat={latitude:0.######}&lon={longitude:0.######}&limit=1&lang=en");
            using var response = await _httpClient.GetAsync(url, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
            return Parse(document).FirstOrDefault();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            return null; // a suggestion only: the customer types the address instead
        }
    }

    public async Task<PlaceLocation?> LocateAsync(string query, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return null;
        }
        try
        {
            using var response = await _httpClient.GetAsync($"api/?q={Uri.EscapeDataString(query)}&limit=5&lang=en&{Bias}", cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
            if (!document.RootElement.TryGetProperty("features", out var features))
            {
                return null;
            }
            foreach (var feature in features.EnumerateArray())
            {
                if (!feature.TryGetProperty("properties", out var props) || !feature.TryGetProperty("geometry", out var geometry)
                    || !geometry.TryGetProperty("coordinates", out var coordinates) || coordinates.GetArrayLength() < 2)
                {
                    continue;
                }
                string? Get(string name) => props.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
                if (Get("countrycode") is { } country && !country.Equals("US", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                var label = string.Join(", ", new[] { Get("city") ?? Get("locality") ?? Get("name"), Get("state") }.Where(v => !string.IsNullOrWhiteSpace(v)));
                return new PlaceLocation(coordinates[1].GetDouble(), coordinates[0].GetDouble(), label);
            }
            return null;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    // Found when a nearby place's name matches the business name (ignoring case and punctuation).
    public async Task<bool?> ExistsAsync(string name, CancellationToken cancellationToken = default)
    {
        static string Key(string value) => new string(value.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();
        var wanted = Key(name);
        if (wanted.Length < 4)
        {
            return null;
        }
        try
        {
            using var response = await _httpClient.GetAsync($"api/?q={Uri.EscapeDataString(name)}&limit=10&lang=en&{Bias}", cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }
            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
            if (!document.RootElement.TryGetProperty("features", out var features))
            {
                return false;
            }
            foreach (var feature in features.EnumerateArray())
            {
                if (feature.TryGetProperty("properties", out var props) && props.TryGetProperty("name", out var found)
                    && found.ValueKind == JsonValueKind.String && found.GetString() is { } placeName
                    && Similar(Key(placeName), wanted))
                {
                    return true;
                }
            }
            return false;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    // One name contains the other and they're of similar length ("Bayside Auto Body" and
    // "Bayside Auto Body Inc", not "Fix-Auto" and "Route 1 Quick Fix Auto").
    private static bool Similar(string a, string b) =>
        (a.Contains(b) || b.Contains(a)) && Math.Min(a.Length, b.Length) >= 0.75 * Math.Max(a.Length, b.Length);

    private static List<AddressSuggestion> Parse(JsonDocument document)
    {
        var suggestions = new List<AddressSuggestion>();
        if (!document.RootElement.TryGetProperty("features", out var features))
        {
            return suggestions;
        }

        foreach (var feature in features.EnumerateArray())
        {
            if (!feature.TryGetProperty("properties", out var props))
            {
                continue;
            }

            string? Get(string name) => props.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
                ? value.GetString()
                : null;

            var houseNumber = Get("housenumber");
            var streetName = Get("street") ?? Get("name");
            var street = string.IsNullOrEmpty(houseNumber) ? streetName : $"{houseNumber} {streetName}";
            var city = Get("city") ?? Get("locality") ?? Get("county");
            var state = Get("state");
            var zip = Get("postcode");

            if (string.IsNullOrWhiteSpace(street))
            {
                continue;
            }

            var displayNameParts = new[] { street, city, state, zip }
                .Where(part => !string.IsNullOrWhiteSpace(part));

            suggestions.Add(new AddressSuggestion(
                DisplayName: string.Join(", ", displayNameParts),
                Street: street ?? string.Empty,
                City: city ?? string.Empty,
                State: state ?? string.Empty,
                Zip: zip ?? string.Empty));
        }

        return suggestions;
    }
}

public record AddressSuggestion(string DisplayName, string Street, string City, string State, string Zip);
