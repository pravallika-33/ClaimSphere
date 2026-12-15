namespace ClaimSphere.Api.Models;

// Someone claiming against a policyholder who isn't the policyholder (LOB_EXPANSION_PLAN.md §3.3,
// §9.1): e.g. a visitor injured at a business insured for General Liability. Not a Customer and has
// no login. Used from the Liability family (Phase 7).
public class ThirdPartyClaimant
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Email { get; set; }
    public string? Phone { get; set; }
    public string? Address { get; set; }

    public bool RepresentedByAttorney { get; set; }
    public string? AttorneyName { get; set; }
    public string? AttorneyContact { get; set; }

    // What the claimant (or their attorney) asks for, when stated.
    public decimal? DemandAmount { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
