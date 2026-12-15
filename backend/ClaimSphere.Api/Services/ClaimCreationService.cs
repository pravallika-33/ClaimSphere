using ClaimSphere.Api.Services.ClaimMoney;
using ClaimSphere.Api.Controllers;
using ClaimSphere.Api.Data;
using ClaimSphere.Api.Models;
using ClaimSphere.Api.Services.ClaimRules;
using ClaimSphere.Api.Services.Intake;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace ClaimSphere.Api.Services;

// The actual claim-creation/validation logic, extracted out of ClaimsController.CreateClaim
// so ClaimDraftsController.Finalize can reuse the exact same rules rather than duplicating
// them — both a direct customer submission and a finalized draft go through this one path.
public class ClaimCreationService
{
    private readonly ApplicationDbContext _context;
    private readonly AssignmentService _assignmentService;
    private readonly IActivityLogger _activityLogger;
    private readonly INumberGenerator _numbers;
    private readonly IntakeOptions _intakeOptions;

    public ClaimCreationService(ApplicationDbContext context, AssignmentService assignmentService, IActivityLogger activityLogger,
        INumberGenerator numbers, IOptions<IntakeOptions>? intakeOptions = null)
    {
        _context = context;
        _assignmentService = assignmentService;
        _activityLogger = activityLogger;
        _numbers = numbers;
        _intakeOptions = intakeOptions?.Value ?? new IntakeOptions();
    }

    // The car checks live with the Auto family's rules (LOB Phase 2); kept here for existing callers.
    internal static (int? VehicleId, string? Error) ResolveVehicle(Policy policy, int? requestedVehicleId, int customerId) =>
        AutoClaimIntake.ResolveVehicle(policy, requestedVehicleId, customerId);

    // Stage 6: the claim, its team (the first time), first reserve, coverages and log rows are saved together or not at all.
    public Task<ClaimCreationResult> CreateClaimAsync(CreateClaimRequest request, int customerId) =>
        _context.AllOrNothingAsync(() => CreateClaimCoreAsync(request, customerId), result => result.Success);

    private async Task<ClaimCreationResult> CreateClaimCoreAsync(CreateClaimRequest request, int customerId)
    {
        // The cost may be unknown only while the repair estimate is still to come (smart intake).
        if (request.EstimatedLossAmount is null ? !request.RepairEstimatePending && request.CostRange is null : request.EstimatedLossAmount <= 0)
        {
            return ClaimCreationResult.Fail("Estimated loss amount must be greater than 0.");
        }

        if (!request.IncidentLocation.Any(char.IsLetter) || !request.IncidentLocation.Any(char.IsDigit))
        {
            return ClaimCreationResult.Fail("Incident location does not look like a valid address.");
        }

        var customerExists = await _context.Customers.AnyAsync(c => c.Id == customerId);
        if (!customerExists)
        {
            return ClaimCreationResult.Fail($"Customer {customerId} does not exist.");
        }

        var policy = await _context.Policies
            .AsNoTracking()
            .Include(p => p.Coverages)
            .Include(p => p.Terms)
            .Include(p => p.PolicyVehicles).ThenInclude(pv => pv.Vehicle)
            .Include(p => p.InsuredProperty)
            .FirstOrDefaultAsync(p => p.Id == request.PolicyId);
        if (policy is null)
        {
            return ClaimCreationResult.Fail($"Policy {request.PolicyId} does not exist.");
        }

        // Same rule as the wizard's live check (ClaimEligibilityService.CheckIncidentDateAsync),
        // enforced again here so a direct API call can't submit a future incident.
        if (request.IncidentDate > DateOnly.FromDateTime(DateTime.UtcNow))
        {
            return ClaimCreationResult.Fail("Incident date cannot be in the future.");
        }

        if (request.IncidentDate < policy.EffectiveDate || request.IncidentDate > policy.ExpirationDate)
        {
            return ClaimCreationResult.Fail(
                $"Incident date {request.IncidentDate} is outside policy {request.PolicyId}'s coverage period ({policy.EffectiveDate} to {policy.ExpirationDate}).");
        }

        if (policy.CustomerId != customerId)
        {
            return ClaimCreationResult.Fail($"Policy {request.PolicyId} does not belong to customer {customerId}.");
        }

        // Stage 6: a policy that ended over a year ago takes no new claims, and a cancelled one covers
        // nothing from its cancellation date on.
        if ((PolicyStatusRules.CannotReportError(policy, BusinessClock.Today)
            ?? PolicyStatusRules.CancelledError(policy, request.IncidentDate)) is { } statusError)
        {
            return ClaimCreationResult.Fail(statusError);
        }

        // Everything above is shared by every product; the rest depends on the policy's family.
        var intake = ClaimRulesRegistry.IntakeFor(policy.ProductLine);
        if (intake is null)
        {
            return ClaimCreationResult.Fail(ClaimRulesRegistry.NotAvailable);
        }

        var itemResult = intake.ResolveInsuredItem(policy, request, customerId);
        if (itemResult.Error is not null)
        {
            return ClaimCreationResult.Fail(itemResult.Error);
        }
        var item = itemResult.Item!;

        // The claim belongs to the term that covered the incident date.
        var term = policy.Terms.FirstOrDefault(t => t.Covers(request.IncidentDate));
        if (term is null)
        {
            return ClaimCreationResult.Fail($"Policy {request.PolicyId} has no term covering {request.IncidentDate}.");
        }

        // C2: an item added to (or taken off) the policy is covered only between those dates.
        if (intake.NotCoveredOnError(policy, item, request.IncidentDate) is { } coverageDateError)
        {
            return ClaimCreationResult.Fail(coverageDateError);
        }

        var coverageResult = intake.DeriveCoverages(policy, request);
        if (coverageResult.Error is not null)
        {
            return ClaimCreationResult.Fail(coverageResult.Error);
        }
        var includedCoverageIds = coverageResult.IncludedCoverageIds;

        // The family's team; created the first time it's needed (Property Claims arrived with LOB Phase 4b).
        var department = await _context.Departments.FirstOrDefaultAsync(d => d.Name == intake.DepartmentName);
        if (department is null)
        {
            department = new Department { Name = intake.DepartmentName };
            _context.Departments.Add(department);
            await _context.SaveChangesAsync();
        }

        // Documents the customer will send later don't hold the claim back: it is assigned now,
        // and each one gets a due date. Approval waits until they arrive or are waived.
        var now = DateTime.UtcNow;
        var promised = new List<ClaimDocumentType>();
        if (request.PoliceReportStatus == PoliceReportStatus.Pending) promised.Add(ClaimDocumentType.PoliceReport);
        if (request.RepairEstimatePending) promised.Add(ClaimDocumentType.RepairEstimate);
        if (request.PhotosPending) promised.Add(ClaimDocumentType.DamagePhoto);
        if (request.FireReportPending) promised.Add(ClaimDocumentType.FireReport);

        var claim = new Claim
        {
            // Taken before the first save, so a claim never exists without its number.
            ClaimNumber = await _numbers.NextClaimNumberAsync(),
            PolicyId = request.PolicyId,
            PolicyTermId = term.Id,
            CustomerId = customerId,
            DepartmentId = department.Id,
            AssignedEmployeeId = null,
            IncidentType = request.IncidentType,
            IncidentTypeLabel = request.IncidentTypeLabel,
            IncidentDescription = request.IncidentDescription,
            IncidentDate = request.IncidentDate,
            IncidentTime = request.IncidentTime,
            IncidentLocation = request.IncidentLocation,
            EstimatedLossAmount = request.EstimatedLossAmount,
            ReportedLossAmount = request.EstimatedLossAmount,
            PoliceReportStatus = request.PoliceReportStatus,
            Status = ClaimStatus.New,
            Severity = intake.Severity(request, item),
            IntakeJson = request.IntakeJson,
        };

        intake.ApplyDetails(claim, request, item);
        PropertyClaimIntake.NoteVacancy(claim, policy);
        if (ClaimRulesRegistry.ClaimantError(claim) is { } claimantError)
        {
            return ClaimCreationResult.Fail(claimantError);
        }

        foreach (var type in promised)
        {
            claim.PendingDocuments.Add(new ClaimPendingDocument
            {
                DocumentType = type, PromisedAt = now, DueAt = now.AddDays(_intakeOptions.DocumentDueDays),
            });
        }

        // No adjuster yet: one is assigned after automatic approval has been tried (C3).
        _context.Claims.Add(claim);
        await _context.SaveChangesAsync();

        // LOB Phase 3: the reported cost is the first reserve (none yet when the cost isn't known).
        if (claim.EstimatedLossAmount is { } reportedCost)
        {
            await ClaimLedger.SetReserveToAsync(_context, claim, reportedCost, ClaimLedger.Today, null, "Cost reported when filed");
        }

        foreach (var coverageId in includedCoverageIds)
        {
            _context.ClaimCoverages.Add(new ClaimCoverage { ClaimId = claim.Id, PolicyCoverageId = coverageId });
        }

        // Logged once the claim has an Id; persisted by the same save as its coverages.
        _activityLogger.Log(ActivityAction.ClaimSubmitted, claim.Id, nameof(Claim), claim.Id, newState: claim.Status.ToString(),
            reason: request.SubmissionNote);
        foreach (var pending in claim.PendingDocuments)
        {
            _activityLogger.Log(ActivityAction.DocumentPromised, claim.Id, nameof(ClaimPendingDocument), pending.Id,
                newState: $"{Words(pending.DocumentType)} due {pending.DueAt:d MMM yyyy}");
        }
        await _context.SaveChangesAsync();

        return ClaimCreationResult.Ok(claim);
    }

    private static string Words(ClaimDocumentType type) => type switch
    {
        ClaimDocumentType.PoliceReport => "Police report",
        ClaimDocumentType.RepairEstimate => "Repair estimate",
        ClaimDocumentType.DamagePhoto => "Damage photos",
        ClaimDocumentType.FireReport => "Fire department report",
        ClaimDocumentType.RepairInvoice => "Final repair invoice",
        _ => "Document",
    };

    // The Auto family's severity and car-cover-date rules (AutoClaimIntake); kept here for existing callers.
    public static ClaimSeverity SeverityFor(decimal? amount, string? costRange, IncidentFacts facts, IncidentType incidentType, decimal vehicleValue) =>
        AutoClaimIntake.SeverityFor(amount, costRange, facts, incidentType, vehicleValue);

    public static string? CoverageDateError(PolicyVehicle link, DateOnly incidentDate) =>
        AutoClaimIntake.CoverageDateError(link, incidentDate);

    public static ClaimSeverity CalculateSeverity(decimal estimatedLossAmount)
    {
        if (estimatedLossAmount < 3000m)
        {
            return ClaimSeverity.Low;
        }

        if (estimatedLossAmount < 10000m)
        {
            return ClaimSeverity.Medium;
        }

        return ClaimSeverity.High;
    }
}

public class ClaimCreationResult
{
    public bool Success { get; private init; }
    public string? ErrorMessage { get; private init; }
    public Claim? Claim { get; private init; }

    public static ClaimCreationResult Ok(Claim claim) => new() { Success = true, Claim = claim };
    public static ClaimCreationResult Fail(string message) => new() { Success = false, ErrorMessage = message };
}
