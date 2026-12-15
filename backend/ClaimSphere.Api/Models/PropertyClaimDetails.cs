namespace ClaimSphere.Api.Models;

// What only a Property-family claim has (LOB Phase 4b), like AutoClaimDetails for cars: the insured
// home and what the customer reported about the damage. Stored in its own table and loaded with the claim.
public class PropertyClaimDetails
{
    public int InsuredPropertyId { get; set; }
    public InsuredProperty InsuredProperty { get; set; } = null!;

    // What was damaged; each maps to a homeowners coverage (PropertyClaimIntake).
    public bool HouseDamaged { get; set; }             // Dwelling (A)
    public bool OtherStructuresDamaged { get; set; }   // Other Structures (B)
    public bool BelongingsDamaged { get; set; }        // Personal Property (C)
    public bool StayedElsewhere { get; set; }          // Loss of Use (D)
    public DateOnly? StayedElsewhereSince { get; set; }

    public bool? SafeToLiveIn { get; set; }
    public bool FireDepartmentCalled { get; set; }
    public string? FireReportNumber { get; set; }

    // The home was empty (no one living there) when the claim came in: fire and vandalism cover may be
    // limited after 60 days empty, so the adjuster is told.
    public bool HomeWasVacant { get; set; }
}
