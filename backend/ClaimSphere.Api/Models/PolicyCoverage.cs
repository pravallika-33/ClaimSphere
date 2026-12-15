namespace ClaimSphere.Api.Models;

// One row per CoverageType per Policy (always all 5, even when not included) so a
// policy's coverage set is always the same shape to query/display, rather than
// having to distinguish "row missing" from "not included".
public class PolicyCoverage
{
    public int Id { get; set; }

    public int PolicyId { get; set; }
    public Policy Policy { get; set; } = null!;
    // The term these limits and deductibles belong to (Phase 1): a renewal gets its own rows.
    public int PolicyTermId { get; set; }
    public PolicyTerm PolicyTerm { get; set; } = null!;

    public CoverageType CoverageType { get; set; }
    public bool IsIncluded { get; set; }

    // Only the fields relevant to this CoverageType are populated; the rest stay null.
    public decimal? Limit { get; set; }             // Collision/Comprehensive: flat coverage cap; RoadsideMobility: benefit cap
    public decimal? Deductible { get; set; }         // Collision/Comprehensive only
    public decimal? PerPersonLimit { get; set; }      // Bodily Injury Liability only
    public decimal? PerAccidentLimit { get; set; }    // Property Damage Liability and Bodily Injury Liability; Personal Liability (per occurrence)

    // Homeowners details (LOB Phase 4a); null for every other coverage.
    public int? ExtendedReplacementPercent { get; set; }   // Dwelling: pays up to this % above the limit to rebuild (25, 50)
    public SettlementBasis? SettlementBasis { get; set; }  // Personal Property: replacement cost or actual cash value
    public int? LimitMonths { get; set; }                   // Loss of Use: for up to this many months
    public decimal? AggregateLimit { get; set; }            // Liability: aggregate; Employer's Liability: disease policy limit (stage 5)

    public ICollection<ClaimCoverage> ClaimCoverages { get; set; } = new List<ClaimCoverage>();
}
