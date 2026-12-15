using ClaimSphere.Api.Services.ClaimRules;
using ClaimSphere.Api.Models;

namespace ClaimSphere.Api.Services;

public record IncidentFacts(
    bool OwnVehicleDamaged,
    bool OtherPropertyDamaged,
    bool OtherPersonInjured,
    bool NeededTowingOrRental)
{
    public bool Any => OwnVehicleDamaged || OtherPropertyDamaged || OtherPersonInjured || NeededTowingOrRental;

    public static IncidentFacts From(Claim claim) =>
        new(claim.Auto!.OwnVehicleDamaged, claim.Auto!.OtherPropertyDamaged, claim.Auto!.OtherPersonInjured, claim.Auto!.NeededTowingOrRental);
}

// One potential coverage component of a claim: a reported fact, the coverage it maps to,
// and whether this policy includes it. CoverageType is null when the fact can't be mapped
// deterministically (own-vehicle damage with an "Other / Not sure" cause) — the adjuster
// decides; that is never treated as a denial.
public record CoverageComponent(
    IncidentFact Fact,
    CoverageType? CoverageType,
    int? PolicyCoverageId,
    bool IsIncluded,
    string Message);

// Incident facts → potential coverage components (Policy/Vehicle rules §9-§10). The
// customer never picks coverages; the backend derives them here, and only included
// components become ClaimCoverage rows that Verification/Evaluation work on.
public static class CoverageComponents
{
    // Own-vehicle damage depends on the cause: collision damage is Collision; theft,
    // weather and vandalism are Comprehensive. Anything else needs an adjuster.
    public static CoverageType? OwnVehicleCoverage(IncidentType cause) => cause switch
    {
        IncidentType.CollisionWithVehicleOrObject => CoverageType.Collision,
        IncidentType.Theft or IncidentType.WeatherOrNaturalEvent or IncidentType.Vandalism => CoverageType.Comprehensive,
        _ => null,
    };

    // A saved claim's components: a home claim's from what was damaged (LOB Phase 4b), a car claim's from its facts.
    // Car and home claims map reported facts to coverages; Liability and Workers' Comp claims (stage 5) have
    // no such facts, so none.
    public static List<CoverageComponent> ForClaim(Claim claim, IEnumerable<PolicyCoverage> policyCoverages) =>
        claim.Property is { } home ? PropertyClaimIntake.Components(HomeFacts.From(home), policyCoverages)
        : claim.Auto is not null ? Derive(claim.IncidentType, IncidentFacts.From(claim), policyCoverages)
        : new List<CoverageComponent>();

    public static List<CoverageComponent> Derive(IncidentType cause, IncidentFacts facts, IEnumerable<PolicyCoverage> policyCoverages)
    {
        var coverages = policyCoverages.ToList();
        var components = new List<CoverageComponent>();

        void Add(IncidentFact fact, CoverageType? type)
        {
            if (type is null)
            {
                components.Add(new CoverageComponent(fact, null, null, false,
                    "An adjuster will determine which coverage applies to this damage."));
                return;
            }

            var coverage = coverages.FirstOrDefault(c => c.CoverageType == type);
            var included = coverage?.IsIncluded == true;
            components.Add(new CoverageComponent(fact, type, coverage?.Id, included,
                included
                    ? $"{Label(type.Value)} is included on this policy."
                    : $"{Label(type.Value)} is not included on this policy. It is recorded for the adjuster but cannot be paid."));
        }

        if (facts.OwnVehicleDamaged) Add(IncidentFact.OwnVehicleDamaged, OwnVehicleCoverage(cause));
        if (facts.OtherPropertyDamaged) Add(IncidentFact.OtherPropertyDamaged, CoverageType.PropertyDamageLiability);
        if (facts.OtherPersonInjured) Add(IncidentFact.OtherPersonInjured, CoverageType.BodilyInjuryLiability);
        if (facts.NeededTowingOrRental) Add(IncidentFact.NeededTowingOrRental, CoverageType.RoadsideMobility);

        return components;
    }

    public static string Label(CoverageType type) => type switch
    {
        CoverageType.Collision => "Collision",
        CoverageType.Comprehensive => "Comprehensive",
        CoverageType.PropertyDamageLiability => "Property Damage Liability",
        CoverageType.BodilyInjuryLiability => "Bodily Injury Liability",
        CoverageType.RoadsideMobility => "Roadside & Mobility",
        CoverageType.Dwelling => "Dwelling",
        CoverageType.OtherStructures => "Other Structures",
        CoverageType.PersonalProperty => "Personal Property",
        CoverageType.LossOfUse => "Loss of Use",
        CoverageType.PersonalLiability => "Personal Liability",
        CoverageType.MedicalPayments => "Medical Payments",
        CoverageType.HiredAndNonOwnedAuto => "Hired & Non-owned Auto",
        CoverageType.FairRentalValue => "Fair Rental Value",
        CoverageType.LossAssessment => "Loss Assessment",
        CoverageType.BodilyInjuryAndPropertyDamage => "Bodily Injury & Property Damage",
        CoverageType.PersonalAndAdvertisingInjury => "Personal & Advertising Injury",
        CoverageType.PremisesMedicalPayments => "Premises Medical Payments",
        CoverageType.DamageToRentedPremises => "Damage to Rented Premises",
        CoverageType.ProfessionalLiability => "Professional Liability",
        CoverageType.BreachResponse => "Breach Response",
        CoverageType.CyberBusinessInterruption => "Cyber Business Interruption",
        CoverageType.NetworkSecurityAndPrivacyLiability => "Network Security & Privacy Liability",
        CoverageType.EmploymentPracticesLiability => "Employment Practices Liability",
        CoverageType.DirectorsAndOfficersSideA => "D&O Side A",
        CoverageType.DirectorsAndOfficersSideB => "D&O Side B",
        CoverageType.DirectorsAndOfficersSideC => "D&O Side C",
        CoverageType.MedicalProfessionalLiability => "Medical Professional Liability",
        CoverageType.WorkersCompensation => "Workers' Compensation",
        CoverageType.EmployersLiability => "Employer's Liability",
        _ => type.ToString(),
    };
}
