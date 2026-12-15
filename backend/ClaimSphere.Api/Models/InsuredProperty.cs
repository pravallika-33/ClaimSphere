namespace ClaimSphere.Api.Models;

// The home insured by a Homeowners policy (LOB Phase 4a): one per policy.
public class InsuredProperty
{
    public int Id { get; set; }

    public int PolicyId { get; set; }

    public string Street { get; set; } = string.Empty;
    public string City { get; set; } = string.Empty;
    public string State { get; set; } = string.Empty;   // 2 letters
    public string Zip { get; set; } = string.Empty;     // 5 digits

    public int YearBuilt { get; set; }
    public ConstructionType ConstructionType { get; set; }
    public int? SquareFeet { get; set; }

    // What it would cost to rebuild the whole house today; the Dwelling limit is normally about this.
    public decimal ReplacementCost { get; set; }

    // The roof's age drives depreciation when it's damaged (step 4c).
    public int RoofYear { get; set; }
    public RoofMaterial RoofMaterial { get; set; }

    public Occupancy Occupancy { get; set; }

    // Named on large payments for the house, like a car's lienholder. Null when there is no mortgage.
    public string? MortgageCompany { get; set; }
    public string? MortgageLoanNumber { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public string DisplayAddress => $"{Street}, {City}, {State} {Zip}";
}
