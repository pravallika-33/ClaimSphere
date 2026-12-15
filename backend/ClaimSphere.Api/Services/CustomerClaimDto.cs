using ClaimSphere.Api.Data;
using ClaimSphere.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace ClaimSphere.Api.Services;

// What a customer receives for their own claim (03 Remaining Work #6). Field names match the
// entity's JSON so the customer pages read it unchanged, but internal data never leaves the
// server: no severity, payable or evaluation amounts, review timestamps, or the adjuster's
// workload/level. Needs Policy, Vehicle, AssignedEmployee and ClaimCoverages.PolicyCoverage loaded.
public record CustomerClaimDto(
    int Id,
    string ClaimNumber,
    ClaimStatus Status,
    DecisionType? DecisionType,
    string? DecisionReason,
    DateTime CreatedAt,
    DateTime? ClosedAt,
    IncidentType IncidentType,
    string IncidentTypeLabel,
    string IncidentDescription,
    DateOnly IncidentDate,
    TimeOnly IncidentTime,
    string IncidentLocation,
    bool OwnVehicleDamaged,
    bool OtherPropertyDamaged,
    bool OtherPersonInjured,
    bool NeededTowingOrRental,
    decimal? EstimatedLossAmount,
    PoliceReportStatus PoliceReportStatus,
    int PolicyId,
    CustomerClaimPolicyDto? Policy,
    int VehicleId,
    CustomerClaimVehicleDto? Vehicle,
    int? AssignedEmployeeId,
    CustomerClaimAdjusterDto? AssignedEmployee,
    // The adjuster finished reviewing (evaluation finalized): drives the customer's stepper.
    bool ReviewCompleted,
    List<CustomerClaimCoverageDto> ClaimCoverages,
    // Documents the customer promised to send later; never the adjuster's waiver reason.
    List<CustomerPendingDocumentDto> PendingDocuments,
    // A home claim's home and what was damaged (LOB Phase 4b); null for car claims.
    CustomerClaimHomeDto? Home = null,
    // A Liability or Workers' Comp claim's facts (stage 5); never its money record.
    CustomerClaimBusinessDto? Business = null)
{
    public static CustomerClaimDto From(Claim claim) => new(
        claim.Id,
        claim.ClaimNumber,
        claim.Status,
        claim.DecisionType,
        claim.DecisionReason,
        claim.CreatedAt,
        claim.ClosedAt,
        claim.IncidentType,
        claim.IncidentTypeLabel,
        claim.IncidentDescription,
        claim.IncidentDate,
        claim.IncidentTime,
        claim.IncidentLocation,
        claim.Auto?.OwnVehicleDamaged ?? false,
        claim.Auto?.OtherPropertyDamaged ?? false,
        claim.Auto?.OtherPersonInjured ?? false,
        claim.Auto?.NeededTowingOrRental ?? false,
        claim.EstimatedLossAmount,
        claim.PoliceReportStatus,
        claim.PolicyId,
        claim.Policy is null ? null : new CustomerClaimPolicyDto(
            claim.Policy.Id, claim.Policy.PolicyNumber, claim.Policy.EffectiveDate, claim.Policy.ExpirationDate),
        claim.Auto?.VehicleId ?? 0,
        claim.Auto?.Vehicle is not { } car ? null : new CustomerClaimVehicleDto(car.Id, car.Year, car.Make, car.Model),
        claim.AssignedEmployeeId,
        claim.AssignedEmployee is null ? null : new CustomerClaimAdjusterDto(
            claim.AssignedEmployee.FirstName, claim.AssignedEmployee.LastName, claim.AssignedEmployee.Email),
        claim.EvaluationCompletedAt is not null,
        claim.ClaimCoverages
            .Where(cc => cc.PolicyCoverage is not null)
            .Select(cc => new CustomerClaimCoverageDto(cc.Id, new CustomerPolicyCoverageDto(
                cc.PolicyCoverage.CoverageType, cc.PolicyCoverage.IsIncluded, cc.PolicyCoverage.Limit,
                cc.PolicyCoverage.Deductible, cc.PolicyCoverage.PerPersonLimit, cc.PolicyCoverage.PerAccidentLimit, cc.PolicyCoverage.AggregateLimit)))
            .ToList(),
        claim.PendingDocuments
            .OrderBy(p => p.PromisedAt)
            .Select(p => new CustomerPendingDocumentDto(p.Id, p.DocumentType, p.DueAt, p.ReceivedAt,
                p.WaivedAt is not null, p.IsOverdue))
            .ToList(),
        claim.Property is not { } home ? null : new CustomerClaimHomeDto(
            home.InsuredProperty?.DisplayAddress, home.HouseDamaged, home.OtherStructuresDamaged, home.BelongingsDamaged,
            home.StayedElsewhere, home.StayedElsewhereSince, home.SafeToLiveIn, home.FireDepartmentCalled, home.FireReportNumber,
            ApprovedStatuses.Contains(claim.Status) ? claim.PayableAmount : null,
            ApprovedStatuses.Contains(claim.Status) ? claim.HeldBackAmount : null),
        claim.Liability is null && claim.WorkersComp is null ? null : new CustomerClaimBusinessDto(
            claim.Policy?.InsuredBusiness?.LegalName, claim.ThirdPartyClaimant?.Name, claim.Liability?.Allegation,
            claim.Liability?.LawsuitFiled ?? false, claim.WorkersComp?.InjuredEmployeeName, claim.WorkersComp?.Injury,
            claim.WorkersComp?.BodyPart, claim.WorkersComp?.LostTimeDays, claim.WorkersComp?.BackToWorkOn));

    // Once approved, a home customer sees what is paid now and what after the repair (LOB Phase 4c).
    private static readonly ClaimStatus[] ApprovedStatuses = { ClaimStatus.Approved, ClaimStatus.SettlementInProgress, ClaimStatus.Closed };
}

public record CustomerClaimBusinessDto(string? BusinessName, string? ClaimantName, LiabilityAllegation? Allegation, bool LawsuitFiled,
    string? InjuredEmployeeName, WorkInjuryType? Injury, string? BodyPart, int? LostTimeDays, DateOnly? BackToWorkOn);

public record CustomerClaimHomeDto(string? Address, bool HouseDamaged, bool OtherStructuresDamaged, bool BelongingsDamaged,
    bool StayedElsewhere, DateOnly? StayedElsewhereSince, bool? SafeToLiveIn, bool FireDepartmentCalled, string? FireReportNumber,
    decimal? ApprovedNow = null, decimal? AfterRepairUpTo = null);

// "Not needed any more" is all the customer learns about a waiver.
public record CustomerPendingDocumentDto(int Id, ClaimDocumentType DocumentType, DateTime DueAt, DateTime? ReceivedAt, bool NoLongerNeeded, bool IsOverdue);

public record CustomerClaimPolicyDto(int Id, string PolicyNumber, DateOnly EffectiveDate, DateOnly ExpirationDate);

public record CustomerClaimVehicleDto(int Id, int Year, string Make, string Model);

public record CustomerClaimAdjusterDto(string FirstName, string LastName, string Email);

public record CustomerClaimCoverageDto(int Id, CustomerPolicyCoverageDto PolicyCoverage);

public record CustomerPolicyCoverageDto(
    CoverageType CoverageType,
    bool IsIncluded,
    decimal? Limit,
    decimal? Deductible,
    decimal? PerPersonLimit,
    decimal? PerAccidentLimit,
    decimal? AggregateLimit = null);

public static class CustomerClaimDtoLoader
{
    // Reloads a just-created claim with everything the customer view needs.
    public static async Task<CustomerClaimDto> LoadAsync(ApplicationDbContext context, int claimId)
    {
        var claim = await context.Claims
            .AsNoTracking()
            .Include(c => c.Policy)
            .Include(c => c.Auto!.Vehicle)
            .Include(c => c.Property!.InsuredProperty)
            .Include(c => c.ThirdPartyClaimant)
            .Include(c => c.Policy).ThenInclude(p => p.InsuredBusiness)
            .Include(c => c.AssignedEmployee)
            .Include(c => c.ClaimCoverages).ThenInclude(cc => cc.PolicyCoverage)
            .Include(c => c.PendingDocuments)
            .FirstAsync(c => c.Id == claimId);
        return CustomerClaimDto.From(claim);
    }
}
