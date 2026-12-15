namespace ClaimSphere.Api.Models;

// What only an Auto-family claim has (LOB Phase 1): the insured car and the incident facts about it.
// Stored in its own table (AutoClaimDetails, one row per Auto claim, keyed by the claim) and always
// loaded with its claim. Other families get their own details (PropertyClaimDetails, …) the same way.
public class AutoClaimDetails
{
    // The specific insured vehicle involved — must be on the claim's policy and owned by its customer
    // (enforced in ClaimCreationService).
    public int VehicleId { get; set; }
    public Vehicle Vehicle { get; set; } = null!;

    // Reported incident facts (see IncidentFact). Coverage components are derived from
    // these plus the policy (CoverageComponents.Derive); a fact whose coverage is not
    // included stays recorded and is shown to the adjuster, but is never paid.
    public bool OwnVehicleDamaged { get; set; }
    public bool OtherPropertyDamaged { get; set; }
    public bool OtherPersonInjured { get; set; }
    public bool NeededTowingOrRental { get; set; }

    // Smart intake: the damaged area of the car (Front, Rear, ...).
    public string? DamagedArea { get; set; }
}
