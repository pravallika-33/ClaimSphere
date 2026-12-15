using System.Globalization;
using System.Text.Json;
using ClaimSphere.Api.Data;
using ClaimSphere.Api.Models;
using ClaimSphere.Api.Services.Ai;
using ClaimSphere.Api.Services.Messages;
using Microsoft.EntityFrameworkCore;

using ClaimSphere.Api.Services.ClaimRules;

namespace ClaimSphere.Api.Services;

// Automatic approval (B3): a New claim that passes every check is approved by ClaimSphere on its
// own, by the same C# rules an adjuster's approval goes through. No switch or limits: the checks
// are the gate. Runs after the customer submits or sends a document, and only while the claim is
// New (once an adjuster starts the review, the decision is theirs). The checks are kept on the
// claim either way, so the adjuster sees why a claim was or wasn't approved automatically.
public class AutoApprovalService
{
    public const string SystemEmail = "automatic@claimsphere.internal";
    public const string SystemName = "ClaimSphere (automatic)";

    public const string CheckSeverity = "Low severity";
    public const string CheckRisk = "Low risk";
    public const string CheckEvidence = "Evidence check";
    public const string CheckDocuments = "Documents";
    public const string CheckCoverage = "Coverage";
    public const string CheckLines = "Repair lines";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly CultureInfo Us = CultureInfo.GetCultureInfo("en-US");

    private readonly ApplicationDbContext _context;
    private readonly DocumentAutoReview _autoReview;
    private readonly RiskLevelService _riskLevel;
    private readonly EvidenceCheckService _evidence;
    private readonly ClaimVerificationService _verification;
    private readonly ClaimEvaluationService _evaluation;
    private readonly DocumentAnalysisService _analyses;
    private readonly RepairBenchmarkService _benchmarks;
    private readonly AssignmentService _assignment;
    private readonly IActivityLogger _activityLogger;
    private readonly CustomerNotifier? _notifier;

    public AutoApprovalService(ApplicationDbContext context, DocumentAutoReview autoReview, RiskLevelService riskLevel,
        EvidenceCheckService evidence, ClaimVerificationService verification, ClaimEvaluationService evaluation,
        DocumentAnalysisService analyses, RepairBenchmarkService benchmarks, AssignmentService assignment, IActivityLogger activityLogger,
        CustomerNotifier? notifier = null)
    {
        _context = context;
        _autoReview = autoReview;
        _riskLevel = riskLevel;
        _evidence = evidence;
        _verification = verification;
        _evaluation = evaluation;
        _analyses = analyses;
        _benchmarks = benchmarks;
        _assignment = assignment;
        _activityLogger = activityLogger;
        _notifier = notifier;
    }

    // The system employee automatic approvals are recorded under; created once.
    public static async Task<Employee> EnsureSystemEmployeeAsync(ApplicationDbContext context)
    {
        var system = await context.Employees.FirstOrDefaultAsync(e => e.IsSystem);
        if (system is not null) return system;
        var department = await context.Departments.OrderBy(d => d.Id).FirstAsync();
        system = new Employee
        {
            FirstName = "ClaimSphere", LastName = "(automatic)", Email = SystemEmail, Role = EmployeeRole.Admin,
            DepartmentId = department.Id, DailyCapacity = 0, IsActive = false, IsSystem = true,
        };
        context.Employees.Add(system);
        await context.SaveChangesAsync();
        return system;
    }

    // Checks the claim and, when everything passes, approves it. Null when it wasn't New.
    public async Task<List<AutoCheck>?> TryApproveAsync(int claimId, CancellationToken cancellationToken = default)
    {
        var status = await _context.Claims.Where(c => c.Id == claimId).Select(c => c.Status).FirstAsync(cancellationToken);
        if (status != ClaimStatus.New || !await CarOnlyFeatures.IsCarClaimAsync(_context, claimId, cancellationToken))
        {
            return null;
        }

        await _autoReview.RunAsync(claimId, cancellationToken);
        await _riskLevel.UpdateAsync(claimId, cancellationToken);
        var (checks, estimate, coverage) = await CheckAsync(claimId, cancellationToken);

        var claim = await _context.Claims.FirstAsync(c => c.Id == claimId, cancellationToken);
        claim.AutoApprovalChecksJson = JsonSerializer.Serialize(checks, Json);
        claim.AutoApprovalCheckedAt = DateTime.UtcNow;
        await _context.SaveChangesAsync(cancellationToken);

        if (checks.All(c => c.Passed) && estimate is not null && coverage is not null)
        {
            await ApproveAsync(claim, checks, estimate, coverage, cancellationToken);
        }
        return checks;
    }

    // The six checks. Also returns the confirmed estimate reading and the coverage to evaluate.
    public async Task<(List<AutoCheck> Checks, DocumentAnalysis? Estimate, ClaimCoverage? Coverage)> CheckAsync(int claimId,
        CancellationToken cancellationToken = default)
    {
        var claim = await _context.Claims.AsNoTracking()
            .Include(c => c.Auto!.Vehicle).Include(c => c.PendingDocuments)
            .FirstAsync(c => c.Id == claimId, cancellationToken);
        var checks = new List<AutoCheck>();

        // A confirmed reading of the (latest) repair estimate: what the payout is built from.
        var estimateDocument = await _context.ClaimDocuments.AsNoTracking()
            .Where(d => d.ClaimId == claimId && d.DocumentType == ClaimDocumentType.RepairEstimate)
            .OrderByDescending(d => d.UploadedAt).FirstOrDefaultAsync(cancellationToken);
        var estimate = estimateDocument is null ? null : await _context.DocumentAnalyses
            .Where(a => a.ClaimDocumentId == estimateDocument.Id && a.ReviewOutcome == AnalysisReviewOutcome.Confirmed && a.AppliedToEvaluationAt == null)
            .OrderByDescending(a => a.Id).FirstOrDefaultAsync(cancellationToken);
        var reading = estimate?.ExtractedJson is null ? null : JsonSerializer.Deserialize<RepairEstimateExtraction>(estimate.ExtractedJson, Json);
        var total = reading?.Total ?? reading?.Lines.Sum(l => l.Amount);

        // 1. Low severity.
        checks.Add(new AutoCheck(CheckSeverity, claim.Severity == ClaimSeverity.Low,
            claim.Severity == ClaimSeverity.Low
                ? total is null ? "Low" : $"Estimate {total.Value.ToString("C2", Us)} is under $3,000"
                : $"{claim.Severity} severity{(total is null ? "" : $": estimate {total.Value.ToString("C2", Us)}")}"));

        // 2. Low risk, not under investigation.
        checks.Add(new AutoCheck(CheckRisk, claim.RiskLevel == RiskLevel.Low && !claim.UnderInvestigation,
            claim.UnderInvestigation ? "Under investigation"
            : $"{claim.RiskLevel} risk · {claim.RiskScore} point{(claim.RiskScore == 1 ? "" : "s")}"));

        // 3. Evidence: consistent, nothing open.
        var evidence = await _evidence.GetAsync(claimId, cancellationToken);
        var open = evidence.Findings.Count(f => f.Current && !f.Minor && f.Resolution is null);
        checks.Add(new AutoCheck(CheckEvidence, evidence.Status is EvidenceStatus.Consistent or EvidenceStatus.AllExplained,
            evidence.Status switch
            {
                EvidenceStatus.Consistent => "Consistent: the story holds together",
                EvidenceStatus.AllExplained => "Everything that didn't fit was resolved",
                EvidenceStatus.NotEnough => "Not enough to compare yet",
                _ => $"{open} finding{(open == 1 ? "" : "s")} to look at",
            }));

        // 4. Documents: an estimate, all reviewed, nothing promised or asked for.
        var documents = await _context.ClaimDocuments.AsNoTracking().Where(d => d.ClaimId == claimId).ToListAsync(cancellationToken);
        var pending = documents.Where(d => d.ReviewStatus != DocumentReviewStatus.Reviewed).ToList();
        var promised = claim.PendingDocuments.Count(p => p.IsOutstanding);
        var requests = await _context.InformationRequests.CountAsync(r => r.ClaimId == claimId && r.Status == InformationRequestStatus.Open, cancellationToken);
        string documentsDetail = reading is null ? "No confirmed repair estimate yet"
            : pending.Count > 0 ? $"{string.Join(", ", pending.Select(d => d.FileName))} need{(pending.Count == 1 ? "s" : "")} a review"
            : promised > 0 ? "A promised document hasn't arrived"
            : requests > 0 ? "An information request is open"
            : $"All {documents.Count} reviewed automatically; nothing promised or requested";
        checks.Add(new AutoCheck(CheckDocuments, reading is not null && pending.Count == 0 && promised == 0 && requests == 0, documentsDetail));

        // 5. Coverage: own car only, on an included Collision or Comprehensive.
        var coverages = await _context.ClaimCoverages.Include(cc => cc.PolicyCoverage).Where(cc => cc.ClaimId == claimId).ToListAsync(cancellationToken);
        var ownType = CoverageComponents.OwnVehicleCoverage(claim.IncidentType);
        var coverage = coverages.FirstOrDefault(cc => cc.PolicyCoverage.CoverageType == ownType && cc.PolicyCoverage.IsIncluded);
        var onlyOwnCar = claim.Auto!.OwnVehicleDamaged && !claim.Auto!.OtherPropertyDamaged && !claim.Auto!.OtherPersonInjured && !claim.Auto!.NeededTowingOrRental;
        checks.Add(new AutoCheck(CheckCoverage, onlyOwnCar && coverage is not null,
            !onlyOwnCar ? "Someone else's property, an injury or towing is involved"
            : coverage is null ? $"{(ownType is null ? "No own-car coverage for this kind of incident" : $"{CoverageComponents.Label(ownType.Value)} isn't on the policy")}"
            : $"Own car only · {CoverageComponents.Label(ownType!.Value)}, included ({(coverage.PolicyCoverage.Deductible ?? 0).ToString("C0", Us)} deductible)"));

        // 6. Every repair line at or under the benchmark.
        string linesDetail;
        var linesOk = false;
        if (reading is null || reading.Lines.Count == 0)
        {
            linesDetail = "No repair lines to check";
        }
        else
        {
            var problems = new List<string>();
            foreach (var line in reading.Lines.Where(l => l.Amount > 0))
            {
                var benchmark = line.Category is { } category ? await _benchmarks.GetAsync(claim.Auto!.Vehicle.VehicleClass, category) : null;
                if (benchmark is null) problems.Add($"“{line.Description}” has no benchmark");
                else if (line.Amount > benchmark) problems.Add($"“{line.Description}” is {(line.Amount - benchmark.Value).ToString("C0", Us)} over the benchmark ({line.Amount.ToString("C0", Us)} vs {benchmark.Value.ToString("C0", Us)})");
            }
            linesOk = problems.Count == 0;
            linesDetail = linesOk ? $"All {reading.Lines.Count(l => l.Amount > 0)} at or under the benchmark" : string.Join("; ", problems);
        }
        checks.Add(new AutoCheck(CheckLines, linesOk, linesDetail));

        return (checks, estimate, coverage);
    }

    // The same steps an adjuster takes, under the system employee and logged as ClaimSphere.
    private async Task ApproveAsync(Claim claim, List<AutoCheck> checks, DocumentAnalysis estimate, ClaimCoverage coverage, CancellationToken cancellationToken)
    {
        var system = await EnsureSystemEmployeeAsync(_context);
        using var asSystem = _activityLogger.ActAsSystem(SystemName);

        claim.Status = ClaimStatus.UnderReview;
        _activityLogger.Log(ActivityAction.ClaimStatusChanged, claim.Id, nameof(Claim), claim.Id, ClaimStatus.New.ToString(), ClaimStatus.UnderReview.ToString(),
            "Review started automatically");
        await _context.SaveChangesAsync(cancellationToken);

        var verification = await _verification.VerifyAsync(claim);
        if (!verification.CanComplete)
        {
            await UndoStartAsync(claim, cancellationToken);
            return;
        }
        claim.VerificationCompletedAt = DateTime.UtcNow;
        _activityLogger.Log(ActivityAction.CoverageChecked, claim.Id, nameof(Claim), claim.Id, reason: "Verification completed");
        await _context.SaveChangesAsync(cancellationToken);

        var tracked = await _context.DocumentAnalyses.Include(a => a.Claim).Include(a => a.ClaimDocument).FirstAsync(a => a.Id == estimate.Id, cancellationToken);
        var applied = await _analyses.ApplyToEvaluationAsync(tracked, coverage.Id, system.Id);
        var accepted = applied.Success ? await _evaluation.AcceptSuggestedAsync(claim) : null;
        var finalized = accepted?.Success == true
            ? await _evaluation.FinalizeAsync(claim, new FinalizeEvaluationRequest("Finalized automatically: every line at or under the benchmark."), system.Id)
            : null;
        if (finalized?.Success != true || claim.PayableAmount is not > 0m)
        {
            // Something an adjuster has to look at after all: leave it under review for them.
            _activityLogger.Log(ActivityAction.ClaimStatusChanged, claim.Id, nameof(Claim), claim.Id, reason: "Automatic approval stopped: needs an adjuster");
            await _context.SaveChangesAsync(cancellationToken);
            return;
        }

        var deductible = coverage.PolicyCoverage.Deductible ?? 0m;
        var label = CoverageComponents.Label(coverage.PolicyCoverage.CoverageType).ToLowerInvariant();
        claim.Status = ClaimStatus.Approved;
        claim.DecisionType = DecisionType.Full;
        claim.DecisionReason = $"Your {label} claim has been approved after review of the repair estimate. Your {deductible.ToString("C0", Us)} policy deductible has been applied. Calculated payable: {claim.PayableAmount.Value.ToString("C2", Us)}.";
        claim.AutoApprovedAt = DateTime.UtcNow;
        _context.ClaimNotes.Add(new ClaimNote
        {
            ClaimId = claim.Id,
            EmployeeId = system.Id,
            Text = "Decision note: Approved automatically. " + string.Join(" · ", checks.Select(c => $"{c.Name}: {c.Detail}")),
        });
        _activityLogger.Log(ActivityAction.ClaimDecisionMade, claim.Id, nameof(Claim), claim.Id, ClaimStatus.UnderReview.ToString(), ClaimStatus.Approved.ToString(),
            $"Full approval, payable {claim.PayableAmount:0.00}");
        _activityLogger.Log(ActivityAction.ApprovedAutomatically, claim.Id, nameof(Claim), claim.Id,
            newState: $"Approved automatically · Full · {claim.PayableAmount.Value.ToString("C2", Us)}");
        await _context.SaveChangesAsync(cancellationToken);
        await _assignment.RetryUnassignedAsync(_activityLogger);
        if (_notifier is not null) await _notifier.ApprovedAsync(claim.Id, automatically: true);
    }

    private async Task UndoStartAsync(Claim claim, CancellationToken cancellationToken)
    {
        claim.Status = ClaimStatus.New;
        await _context.SaveChangesAsync(cancellationToken);
    }
}

public record AutoCheck(string Name, bool Passed, string Detail);
