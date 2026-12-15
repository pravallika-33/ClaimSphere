using ClaimSphere.Api.Controllers;
using ClaimSphere.Api.Models;
using ClaimSphere.Api.Services.Intake;

namespace ClaimSphere.Api.Services.ClaimRules;

// What the customer reports about damage to their home (LOB Phase 4b): each item maps to a coverage.
public record HomeFacts(bool HouseDamaged, bool OtherStructuresDamaged, bool BelongingsDamaged, bool StayedElsewhere)
{
    public bool Any => HouseDamaged || OtherStructuresDamaged || BelongingsDamaged || StayedElsewhere;

    public static HomeFacts From(PropertyClaimDetails d) =>
        new(d.HouseDamaged, d.OtherStructuresDamaged, d.BelongingsDamaged, d.StayedElsewhere);
}

// Reporting a Property-family claim (Homeowners first; Dwelling Fire, Renters and Condo later): the
// insured home on the policy, what was damaged → Dwelling / Other Structures / Personal Property /
// Loss of Use, severity, and the Property details. Fire or smoke is the only cause for now.
public sealed class PropertyClaimIntake : IClaimIntake
{
    public static readonly PropertyClaimIntake Instance = new();

    public const string DepartmentNameValue = "Property Claims";
    public const string OnlyFireForNow = "For a home, only fire or smoke damage can be reported online for now.";

    public ProductFamily Family => ProductFamily.Property;

    public string DepartmentName => DepartmentNameValue;

    public InsuredItemResult ResolveInsuredItem(Policy policy, CreateClaimRequest request, int customerId)
    {
        if (policy.InsuredProperty is not { } home)
        {
            return new(null, $"Policy {policy.PolicyNumber} has no insured home on file.");
        }
        if (request.IncidentType != IncidentType.Fire)
        {
            return new(null, OnlyFireForNow);
        }
        return new(new InsuredItem(home.Id, home.ReplacementCost), null);
    }

    // The home is on the policy for its whole term (homes aren't added or removed during a term).
    public string? NotCoveredOnError(Policy policy, InsuredItem item, DateOnly incidentDate) => null;

    public CoverageResult DeriveCoverages(Policy policy, CreateClaimRequest request)
    {
        var facts = Facts(request);
        if (!facts.Any)
        {
            return new(new(), "Tell us what was damaged: select at least one of the listed items.");
        }
        var included = Components(facts, policy.Coverages)
            .Where(c => c.IsIncluded && c.PolicyCoverageId is not null)
            .Select(c => c.PolicyCoverageId!.Value)
            .Distinct()
            .ToList();
        return new(included, null);
    }

    // From the cost (as for cars); with no cost yet, High when the home can't be lived in or the
    // family is staying elsewhere, otherwise Medium.
    public ClaimSeverity Severity(CreateClaimRequest request, InsuredItem item)
    {
        if (request.EstimatedLossAmount is { } amount) return ClaimCreationService.CalculateSeverity(amount);
        return request.CostRange switch
        {
            IntakeCostRanges.Under3000 => ClaimSeverity.Low,
            IntakeCostRanges.From3000To10000 => ClaimSeverity.Medium,
            IntakeCostRanges.Over10000 => ClaimSeverity.High,
            _ when request.SafeToLiveIn == false || request.StayedElsewhere => ClaimSeverity.High,
            _ => ClaimSeverity.Medium,
        };
    }

    public void ApplyDetails(Claim claim, CreateClaimRequest request, InsuredItem item)
    {
        claim.Property = new PropertyClaimDetails
        {
            InsuredPropertyId = item.Id,
            HouseDamaged = request.HouseDamaged,
            OtherStructuresDamaged = request.OtherStructuresDamaged,
            BelongingsDamaged = request.BelongingsDamaged,
            StayedElsewhere = request.StayedElsewhere,
            StayedElsewhereSince = request.StayedElsewhere ? request.StayedElsewhereSince : null,
            SafeToLiveIn = request.SafeToLiveIn,
            FireDepartmentCalled = request.FireDepartmentCalled,
            FireReportNumber = request.FireDepartmentCalled && !string.IsNullOrWhiteSpace(request.FireReportNumber) ? request.FireReportNumber.Trim() : null,
        };
    }

    // ApplyDetails doesn't see the policy, so the empty-home note is set by the caller that has it.
    public static void NoteVacancy(Claim claim, Policy policy)
    {
        if (claim.Property is not null && policy.InsuredProperty?.Occupancy == Occupancy.Vacant)
        {
            claim.Property.HomeWasVacant = true;
        }
    }

    public static HomeFacts Facts(CreateClaimRequest request) =>
        new(request.HouseDamaged, request.OtherStructuresDamaged, request.BelongingsDamaged, request.StayedElsewhere);

    // Each reported item → its coverage, and whether this policy includes it (as CoverageComponents for cars).
    public static List<CoverageComponent> Components(HomeFacts facts, IEnumerable<PolicyCoverage> policyCoverages)
    {
        var coverages = policyCoverages.ToList();
        var components = new List<CoverageComponent>();
        void Add(IncidentFact fact, CoverageType type)
        {
            var coverage = coverages.FirstOrDefault(c => c.CoverageType == type);
            var included = coverage?.IsIncluded == true;
            components.Add(new CoverageComponent(fact, type, coverage?.Id, included,
                included
                    ? $"{CoverageComponents.Label(type)} is included on this policy."
                    : $"{CoverageComponents.Label(type)} is not included on this policy. It is recorded for the adjuster but cannot be paid."));
        }
        if (facts.HouseDamaged) Add(IncidentFact.HouseDamaged, CoverageType.Dwelling);
        if (facts.OtherStructuresDamaged) Add(IncidentFact.OtherStructuresDamaged, CoverageType.OtherStructures);
        if (facts.BelongingsDamaged) Add(IncidentFact.BelongingsDamaged, CoverageType.PersonalProperty);
        if (facts.StayedElsewhere) Add(IncidentFact.StayedElsewhere, CoverageType.LossOfUse);
        return components;
    }
}
