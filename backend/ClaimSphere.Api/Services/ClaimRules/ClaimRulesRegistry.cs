using ClaimSphere.Api.Models;

namespace ClaimSphere.Api.Services.ClaimRules;

// Which family's claim rules a product uses (LOB_EXPANSION_PLAN.md §3.4). Products share their
// family's rules (Personal and Commercial Auto both use the Auto rules). A family gets its rules in
// its own LOB phase; until then its claims can't be reported.
public static class ClaimRulesRegistry
{
    public const string NotAvailable = "Claims for this product can't be reported yet.";

    public static IClaimIntake? IntakeFor(ProductLine product) => BusinessNumbers.FamilyOf(product) switch
    {
        ProductFamily.Auto => AutoClaimIntake.Instance,
        ProductFamily.Property => PropertyClaimIntake.Instance,
        _ => null,
    };

    public static IClaimReserves? ReservesFor(ProductLine product) => BusinessNumbers.FamilyOf(product) switch
    {
        ProductFamily.Auto => AutoClaimReserves.Instance,
        // Property: what is paid now (ACV) and the wear held back until the repair (LOB Phase 4c).
        ProductFamily.Property => PropertyClaimReserves.Instance,
        // Stage 5: Liability splits Loss and defence costs (ALAE); Workers' Comp Medical and wage benefits.
        ProductFamily.Liability => LiabilityClaimReserves.Instance,
        ProductFamily.WorkersComp => WorkersCompClaimReserves.Instance,
        _ => null,
    };

    // A claim's claimant must match its type: an Insured claim (the policyholder claims) names no third
    // party; a ThirdParty claim (Liability, from Phase 7) must name one. Null when consistent.
    public static string? ClaimantError(Claim claim) => claim.ClaimantType switch
    {
        ClaimantType.Insured when claim.ThirdPartyClaimantId is not null || claim.ThirdPartyClaimant is not null =>
            "A claim made by the policyholder can't name a third-party claimant.",
        ClaimantType.ThirdParty when claim.ThirdPartyClaimantId is null && claim.ThirdPartyClaimant is null =>
            "A third-party claim must name the claimant.",
        _ => null,
    };
}
