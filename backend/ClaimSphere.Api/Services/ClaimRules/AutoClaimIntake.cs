using ClaimSphere.Api.Controllers;
using ClaimSphere.Api.Models;
using ClaimSphere.Api.Services.Intake;

namespace ClaimSphere.Api.Services.ClaimRules;

// Reporting an Auto-family claim (Personal and Commercial Auto): the car on the policy, the four
// incident facts → Collision / Comprehensive / liability / roadside, severity, and the Auto details.
// Moved unchanged from ClaimCreationService in LOB Phase 2.
public sealed class AutoClaimIntake : IClaimIntake
{
    public static readonly AutoClaimIntake Instance = new();

    public ProductFamily Family => ProductFamily.Auto;

    public string DepartmentName => "Auto Claims";

    public InsuredItemResult ResolveInsuredItem(Policy policy, CreateClaimRequest request, int customerId)
    {
        var (vehicleId, error) = ResolveVehicle(policy, request.VehicleId, customerId);
        if (error is not null) return new(null, error);
        var vehicle = policy.PolicyVehicles.Select(pv => pv.Vehicle).First(v => v.Id == vehicleId);
        return new(new InsuredItem(vehicle.Id, vehicle.VehicleValue), null);
    }

    public string? NotCoveredOnError(Policy policy, InsuredItem item, DateOnly incidentDate) =>
        CoverageDateError(policy.PolicyVehicles.First(pv => pv.VehicleId == item.Id), incidentDate);

    // The customer reports what happened; coverages are derived here, never chosen by
    // the client. Only included components are linked; not-included ones stay visible
    // through the recorded facts (CoverageComponents.Derive) but can never be paid.
    public CoverageResult DeriveCoverages(Policy policy, CreateClaimRequest request)
    {
        var facts = Facts(request);
        if (!facts.Any)
        {
            return new(new(), "Tell us what happened: select at least one of the listed outcomes.");
        }

        var included = CoverageComponents.Derive(request.IncidentType, facts, policy.Coverages)
            .Where(c => c.IsIncluded && c.PolicyCoverageId is not null)
            .Select(c => c.PolicyCoverageId!.Value)
            .Distinct()
            .ToList();
        return new(included, null);
    }

    public ClaimSeverity Severity(CreateClaimRequest request, InsuredItem item) =>
        SeverityFor(request.EstimatedLossAmount, request.CostRange, Facts(request), request.IncidentType, item.Value);

    public void ApplyDetails(Claim claim, CreateClaimRequest request, InsuredItem item)
    {
        var facts = Facts(request);
        claim.Auto = new AutoClaimDetails
        {
            VehicleId = item.Id,
            OwnVehicleDamaged = facts.OwnVehicleDamaged,
            OtherPropertyDamaged = facts.OtherPropertyDamaged,
            OtherPersonInjured = facts.OtherPersonInjured,
            NeededTowingOrRental = facts.NeededTowingOrRental,
            DamagedArea = request.DamagedArea,
        };
    }

    private static IncidentFacts Facts(CreateClaimRequest request) =>
        new(request.OwnVehicleDamaged, request.OtherPropertyDamaged, request.OtherPersonInjured, request.NeededTowingOrRental);

    // The claim must name a vehicle insured by this policy and owned by this customer
    // (Policy/Vehicle rules §5/§10). A single-vehicle policy may omit it and gets that
    // vehicle; a multi-vehicle policy must name one.
    public static (int? VehicleId, string? Error) ResolveVehicle(Policy policy, int? requestedVehicleId, int customerId)
    {
        var insured = policy.PolicyVehicles.Select(pv => pv.Vehicle).ToList();
        if (insured.Count == 0)
        {
            return (null, $"Policy {policy.Id} has no insured vehicle on file.");
        }

        if (requestedVehicleId is null)
        {
            return insured.Count == 1
                ? (insured[0].Id, null)
                : (null, "Select which insured vehicle was involved.");
        }

        var vehicle = insured.FirstOrDefault(v => v.Id == requestedVehicleId);
        if (vehicle is null || vehicle.CustomerId != customerId)
        {
            return (null, $"Vehicle {requestedVehicleId} is not insured by policy {policy.Id}.");
        }

        return (vehicle.Id, null);
    }

    // Why this car wasn't covered on that date, or null if it was (C2). Shared with the early
    // eligibility checks so both say the same thing.
    public static string? CoverageDateError(PolicyVehicle link, DateOnly incidentDate)
    {
        if (link.CoversOn(incidentDate)) return null;
        var car = link.Vehicle.DisplayName;
        return link.CoveredFrom is { } from && incidentDate < from
            ? $"The {car} is covered on this policy from {from:MMM d, yyyy}; the incident on {incidentDate:MMM d, yyyy} is before that."
            : $"The {car} was covered on this policy until {link.CoveredUntil:MMM d, yyyy}; the incident on {incidentDate:MMM d, yyyy} is after that.";
    }

    // The estimate's amount decides severity. With no estimate yet: the customer's rough range,
    // and with no range either, High only for an injury to someone else or the theft of a car
    // worth $10,000+ (the car's value is the likely cost). Towing alone never makes it High.
    public static ClaimSeverity SeverityFor(decimal? amount, string? costRange, IncidentFacts facts, IncidentType incidentType, decimal vehicleValue)
    {
        if (amount is not null)
        {
            return ClaimCreationService.CalculateSeverity(amount.Value);
        }

        return costRange switch
        {
            IntakeCostRanges.Under3000 => ClaimSeverity.Low,
            IntakeCostRanges.From3000To10000 => ClaimSeverity.Medium,
            IntakeCostRanges.Over10000 => ClaimSeverity.High,
            _ when facts.OtherPersonInjured => ClaimSeverity.High,
            _ when incidentType == IncidentType.Theft && vehicleValue >= 10000m => ClaimSeverity.High,
            _ => ClaimSeverity.Medium,
        };
    }
}
