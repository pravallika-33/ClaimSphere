using ClaimSphere.Api.Controllers;
using ClaimSphere.Api.Models;

namespace ClaimSphere.Api.Services.ClaimRules;

// The family part of reporting a claim (LOB_EXPANSION_PLAN.md §3.4). ClaimCreationService runs the
// checks every product shares (customer, policy, dates, term, number) and asks the claim's family for
// the rest: what was insured, which coverages the reported facts reach, how serious it is, which team
// handles it and the family's own details. Auto today; Property, Liability and Workers' Comp later.
public interface IClaimIntake
{
    ProductFamily Family { get; }

    // The team (Department) claims of this family go to.
    string DepartmentName { get; }

    // The insured item the claim is about (a car, a home, …), or why the request doesn't name a valid one.
    InsuredItemResult ResolveInsuredItem(Policy policy, CreateClaimRequest request, int customerId);

    // Why the item wasn't insured on the incident date, or null if it was.
    string? NotCoveredOnError(Policy policy, InsuredItem item, DateOnly incidentDate);

    // The coverages the reported facts reach (only the included ones are linked to the claim), or why not.
    CoverageResult DeriveCoverages(Policy policy, CreateClaimRequest request);

    ClaimSeverity Severity(CreateClaimRequest request, InsuredItem item);

    // Writes the family's own details onto the new claim (claim.Auto for the Auto family).
    void ApplyDetails(Claim claim, CreateClaimRequest request, InsuredItem item);
}

// The insured item a claim is about: its id and what it is worth (a car's value, a home's replacement cost).
public record InsuredItem(int Id, decimal Value);

public record InsuredItemResult(InsuredItem? Item, string? Error);

public record CoverageResult(List<int> IncludedCoverageIds, string? Error);
