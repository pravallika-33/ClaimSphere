using System.Text.RegularExpressions;
using ClaimSphere.Api.Models;

namespace ClaimSphere.Api.Services;

// The home on a Homeowners policy as the admin enters it (LOB Phase 4a): checked here, with one plain
// message per field. A home rented to tenants needs a Dwelling Fire policy, which isn't available yet.
public static partial class HomeDetails
{
    public const decimal MinReplacementCost = 50_000m;
    public const decimal MaxReplacementCost = 5_000_000m;

    public const string RentedOut =
        "A home rented out to tenants needs a Dwelling Fire policy, not Homeowners. Dwelling Fire comes in a later phase, so this policy can't be issued yet.";

    // Stage 6: a street compared loosely, so "48 Maple Ave." and "48 maple avenue" are the same home.
    public static string StreetKey(string? street)
    {
        if (string.IsNullOrWhiteSpace(street)) return string.Empty;
        var words = Regex.Replace(street.ToLowerInvariant(), "[^a-z0-9 ]", " ")
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(w => StreetWords.GetValueOrDefault(w, w));
        return string.Join(' ', words);
    }

    private static readonly Dictionary<string, string> StreetWords = new()
    {
        ["avenue"] = "ave", ["street"] = "st", ["road"] = "rd", ["drive"] = "dr", ["lane"] = "ln", ["court"] = "ct",
        ["boulevard"] = "blvd", ["place"] = "pl", ["terrace"] = "ter", ["apartment"] = "apt",
        ["north"] = "n", ["south"] = "s", ["east"] = "e", ["west"] = "w",
    };

    public static InsuredProperty? Build(IssueHomeInput? input, int currentYear, Dictionary<string, string> errors)
    {
        if (input is null)
        {
            errors["home"] = "Enter the home this policy insures.";
            return null;
        }

        var street = input.Street?.Trim();
        var city = input.City?.Trim();
        var state = input.State?.Trim().ToUpperInvariant();
        var zip = input.Zip?.Trim();
        if (string.IsNullOrEmpty(street)) errors["homeStreet"] = "Enter the street address.";
        if (string.IsNullOrEmpty(city)) errors["homeCity"] = "Enter the city.";
        if (state is null || !TwoLetters().IsMatch(state)) errors["homeState"] = "Use the 2-letter state, e.g. NJ.";
        if (zip is null || !FiveDigits().IsMatch(zip)) errors["homeZip"] = "A ZIP has 5 digits.";
        if (input.YearBuilt is not { } built || built < 1800 || built > currentYear) errors["homeYearBuilt"] = $"The year built is between 1800 and {currentYear}.";
        if (input.SquareFeet is { } feet && (feet < 200 || feet > 20_000)) errors["homeSquareFeet"] = "Square feet is between 200 and 20,000.";
        if (input.ReplacementCost is not { } cost || cost < MinReplacementCost || cost > MaxReplacementCost)
            errors["homeReplacementCost"] = "The rebuild cost is between $50,000 and $5,000,000.";
        if (input.RoofYear is not { } roof || roof < (input.YearBuilt ?? 1800) || roof > currentYear)
            errors["homeRoofYear"] = "The roof year is between the year built and this year.";
        if (input.Occupancy == Occupancy.Rented) errors["homeOccupancy"] = RentedOut;
        var company = string.IsNullOrWhiteSpace(input.MortgageCompany) ? null : input.MortgageCompany.Trim();
        var loan = string.IsNullOrWhiteSpace(input.MortgageLoanNumber) ? null : input.MortgageLoanNumber.Trim();
        if (company is not null && loan is null) errors["homeMortgage"] = "Enter the mortgage loan number, or tick No mortgage.";

        if (errors.Keys.Any(k => k.StartsWith("home"))) return null;
        return new InsuredProperty
        {
            Street = street!, City = city!, State = state!, Zip = zip!, YearBuilt = input.YearBuilt!.Value,
            ConstructionType = input.ConstructionType, SquareFeet = input.SquareFeet, ReplacementCost = input.ReplacementCost!.Value,
            RoofYear = input.RoofYear!.Value, RoofMaterial = input.RoofMaterial, Occupancy = input.Occupancy,
            MortgageCompany = company, MortgageLoanNumber = company is null ? null : loan,
        };
    }

    [GeneratedRegex("^[A-Z]{2}$")]
    private static partial Regex TwoLetters();

    [GeneratedRegex(@"^\d{5}$")]
    private static partial Regex FiveDigits();
}

public record IssueHomeInput(string? Street, string? City, string? State, string? Zip, int? YearBuilt,
    ConstructionType ConstructionType, int? SquareFeet, decimal? ReplacementCost, int? RoofYear, RoofMaterial RoofMaterial,
    Occupancy Occupancy, string? MortgageCompany = null, string? MortgageLoanNumber = null);
