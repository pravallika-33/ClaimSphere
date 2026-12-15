using ClaimSphere.Api.Data;
using ClaimSphere.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace ClaimSphere.Api.Services;

// Adjuster-side re-verification of a submitted claim. Composes the existing FNOL
// eligibility rules in ClaimEligibilityService (never re-implements them) against the
// claim's own customer/policy/incident/coverages, and adds the review-stage gate for
// completing verification. Deterministic business rules only — no AI.
public class ClaimVerificationService
{
    private readonly ApplicationDbContext _context;
    private readonly ClaimEligibilityService _eligibilityService;

    public ClaimVerificationService(ApplicationDbContext context, ClaimEligibilityService eligibilityService)
    {
        _context = context;
        _eligibilityService = eligibilityService;
    }

    public async Task<ClaimVerificationResult> VerifyAsync(Claim claim)
    {
        var claimedCoverageIds = await _context.ClaimCoverages
            .AsNoTracking()
            .Where(cc => cc.ClaimId == claim.Id)
            .Select(cc => cc.PolicyCoverageId)
            .ToListAsync();

        var policyResult = await _eligibilityService.CheckPolicySelectionAsync(claim.CustomerId, claim.PolicyId, claim.Auto?.VehicleId);
        var dateResult = await _eligibilityService.CheckIncidentDateAsync(claim.PolicyId, claim.IncidentDate);

        var policyCoverages = await _context.PolicyCoverages
            .AsNoTracking()
            .Where(c => c.PolicyId == claim.PolicyId)
            .OrderBy(c => c.CoverageType)
            .ToListAsync();

        // What the customer reported, mapped to coverage. Not-included components are
        // recorded facts for the adjuster to see, not a verification failure.
        var components = CoverageComponents.ForClaim(claim, policyCoverages);

        var checks = new List<EligibilityCheckItem>
        {
            new("Policy belongs to customer and is active", policyResult.Eligible, policyResult.Message),
            new(claim.Property is null ? "Insured vehicle on policy" : "Insured home on policy", policyResult.Eligible, policyResult.Message),
            new("Policy active on incident date", dateResult.Eligible, dateResult.Message),
        };

        var coverages = policyCoverages
            .Select(c =>
            {
                var reported = components.FirstOrDefault(x => x.PolicyCoverageId == c.Id);
                return new CoverageVerificationRow(
                    c.Id, c.CoverageType, c.IsIncluded, claimedCoverageIds.Contains(c.Id),
                    c.Deductible, c.Limit, c.PerPersonLimit, c.PerAccidentLimit,
                    reported is null
                        ? null
                        : reported.IsIncluded ? EligibilityCheckOutcome.PotentiallyCovered : EligibilityCheckOutcome.Ineligible,
                    reported?.Message);
            })
            .ToList();

        var reviewStatuses = await _context.ClaimDocuments
            .Where(d => d.ClaimId == claim.Id)
            .Select(d => d.ReviewStatus)
            .ToListAsync();
        var documentCount = reviewStatuses.Count;
        var reviewedCount = reviewStatuses.Count(s => s == DocumentReviewStatus.Reviewed);
        var pendingCount = reviewStatuses.Count(s => s == DocumentReviewStatus.PendingReview);
        var needsAttentionCount = reviewStatuses.Count(s => s == DocumentReviewStatus.NeedsAttention);
        var openRequestCount = await _context.InformationRequests
            .CountAsync(r => r.ClaimId == claim.Id && r.Status == InformationRequestStatus.Open);

        // Same policy/vehicle/date rules the FNOL submission enforces.
        var checksPassed = policyResult.Eligible && dateResult.Eligible;

        var blockingReasons = new List<string>();
        if (claim.VerificationCompletedAt is not null)
        {
            blockingReasons.Add("Verification has already been completed.");
        }
        if (claim.Status != ClaimStatus.UnderReview)
        {
            blockingReasons.Add("The claim must be Under Review to complete verification.");
        }
        if (!checksPassed)
        {
            blockingReasons.Add("Policy and coverage checks did not pass.");
        }
        if (openRequestCount > 0)
        {
            blockingReasons.Add($"{openRequestCount} information request(s) are still open.");
        }
        // Every piece of evidence must be looked at before verification can complete.
        if (pendingCount > 0)
        {
            blockingReasons.Add($"{pendingCount} document(s) not yet reviewed.");
        }
        if (needsAttentionCount > 0)
        {
            blockingReasons.Add($"{needsAttentionCount} document(s) need attention.");
        }

        return new ClaimVerificationResult(
            checks, coverages, components, documentCount, reviewedCount, pendingCount, needsAttentionCount,
            openRequestCount, checksPassed, blockingReasons.Count == 0, blockingReasons, claim.VerificationCompletedAt);
    }
}

public record CoverageVerificationRow(
    int PolicyCoverageId,
    CoverageType CoverageType,
    bool IsIncluded,
    bool IsClaimed,
    decimal? Deductible,
    decimal? Limit,
    decimal? PerPersonLimit,
    decimal? PerAccidentLimit,
    EligibilityCheckOutcome? Outcome,
    string? Message);

public record ClaimVerificationResult(
    List<EligibilityCheckItem> Checks,
    List<CoverageVerificationRow> Coverages,
    List<CoverageComponent> Components,
    int DocumentCount,
    int ReviewedDocumentCount,
    int PendingReviewDocumentCount,
    int NeedsAttentionDocumentCount,
    int OpenInformationRequestCount,
    bool ChecksPassed,
    bool CanComplete,
    List<string> BlockingReasons,
    DateTime? VerificationCompletedAt);
