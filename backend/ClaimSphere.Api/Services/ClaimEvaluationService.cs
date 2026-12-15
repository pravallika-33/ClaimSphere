using ClaimSphere.Api.Services.ClaimMoney;
using ClaimSphere.Api.Data;
using ClaimSphere.Api.Models;
using Microsoft.EntityFrameworkCore;
using ClaimSphere.Api.Services.Ai;
using Microsoft.Extensions.Options;

using ClaimSphere.Api.Services.ClaimRules;

namespace ClaimSphere.Api.Services;

// Loss evaluation per claimed coverage. Line items (Evaluation design §6–§14): the adjuster
// records repair lines from the estimate and a status for each; the benchmark comes from the
// claim vehicle's class, the suggestion is min(estimate, benchmark), and supported loss,
// deductible, limit and payable are always computed here from the real PolicyCoverage.
// Finalizing writes the totals onto ClaimCoverage/Claim, which is what a Decision uses.
public class ClaimEvaluationService
{
    // Customer-visible explanation on ClaimCoverage.ReductionReason; line reasons stay internal.
    public const string CustomerReductionSummary =
        "Some repair items were reduced or not supported after review of the submitted estimate.";

    private readonly ApplicationDbContext _context;
    private readonly IActivityLogger _activityLogger;
    private readonly RepairBenchmarkService _benchmarks;
    private readonly EvaluationOptions _options;

    public ClaimEvaluationService(
        ApplicationDbContext context,
        IActivityLogger activityLogger,
        RepairBenchmarkService benchmarks,
        IOptions<EvaluationOptions> options)
    {
        _context = context;
        _activityLogger = activityLogger;
        _benchmarks = benchmarks;
        _options = options.Value;
        _auto = new AutoClaimEvaluation(context, benchmarks, _options);
        _property = new PropertyClaimEvaluation(context);
    }

    // The evaluation rules of the claim's product family (LOB Phase 2): Auto, and Property from LOB Phase 4c.
    private readonly IClaimEvaluation _auto;
    private readonly IClaimEvaluation _property;

    private static bool IsHome(IClaimEvaluation rules) => rules is PropertyClaimEvaluation;

    private async Task<IClaimEvaluation> RulesAsync(Claim claim)
    {
        var product = claim.Policy?.ProductLine
            ?? await _context.Policies.Where(p => p.Id == claim.PolicyId).Select(p => p.ProductLine).FirstAsync();
        return BusinessNumbers.FamilyOf(product) switch
        {
            ProductFamily.Auto => _auto,
            ProductFamily.Property => _property,
            _ => throw new FeatureNotAvailableException(ClaimRulesRegistry.NotAvailable),
        };
    }

    public async Task<ClaimEvaluationResult> GetAsync(Claim claim)
    {
        var rules = await RulesAsync(claim);
        var claimCoverages = await LoadClaimCoveragesAsync(claim.Id);
        var subject = await rules.LoadSubjectAsync(claim);

        // The current (latest) version per coverage.
        var evaluations = await _context.ClaimEvaluations
            .AsNoTracking()
            .Include(e => e.LineItems)
            .Where(e => e.ClaimId == claim.Id)
            .ToListAsync();
        var current = CurrentVersions(evaluations);
        var finalizeBlockers = await GetFinalizeBlockersAsync(rules, claim, claimCoverages.Where(cc => IsEvaluable(rules, cc)).ToList(), current, subject.Value);

        // Evidence that arrived after the current evaluation was finalized. Nothing changes
        // automatically; the adjuster decides whether it makes the evaluation out of date.
        var finalizedAt = current.Where(e => e.Status == EvaluationStatus.Finalized).Select(e => e.FinalizedAt).Min();
        var newEvidence = finalizedAt is null
            ? new List<NewEvidenceDto>()
            : await _context.ClaimDocuments.AsNoTracking()
                .Where(d => d.ClaimId == claim.Id && d.UploadedAt > finalizedAt)
                .OrderBy(d => d.UploadedAt)
                .Select(d => new NewEvidenceDto(d.Id, d.DocumentType, d.FileName, d.UploadedAt))
                .ToListAsync();

        var versions = evaluations
            .OrderBy(e => e.ClaimCoverageId).ThenByDescending(e => e.Version)
            .Select(e => new EvaluationVersionDto(
                e.Id, e.ClaimCoverageId, e.Version, e.Status, e.SupportedLossAmount, e.PayableAmount,
                e.CreatedAt, e.FinalizedAt, e.StaleAt, e.StaleReason))
            .ToList();

        var home = IsHome(rules) ? await HomeSummaryAsync(claim, claimCoverages, current) : null;
        return BuildResult(rules, claim, claimCoverages, subject, current, finalizeBlockers, newEvidence, versions, subject.Benchmarks, home);
    }

    // A home claim's totals, the kinds of item with their lifespans, and warnings (LOB Phase 4c).
    private async Task<HomeEvaluationSummary> HomeSummaryAsync(Claim claim, List<ClaimCoverage> claimCoverages, List<ClaimEvaluation> current)
    {
        var lifespans = await _context.ItemLifespans.AsNoTracking().OrderBy(i => i.SortOrder)
            .Select(i => new ItemLifespanDto(i.Id, i.Name, i.ForCoverage, i.LifespanYears)).ToListAsync();
        var since = await _context.Claims.Where(c => c.Id == claim.Id).Select(c => c.Property!.StayedElsewhereSince).FirstOrDefaultAsync();
        var warnings = new List<string>();
        foreach (var evaluation in current)
        {
            var coverage = claimCoverages.FirstOrDefault(cc => cc.Id == evaluation.ClaimCoverageId)?.PolicyCoverage;
            if (coverage is null) continue;
            if (coverage.CoverageType == CoverageType.Dwelling && coverage.Limit is { } limit && evaluation.SupportedLossAmount >= limit)
            {
                warnings.Add("The house's replacement cost reaches the Dwelling limit: check the extended replacement and whether the home is a total loss.");
            }
            if (coverage.CoverageType == CoverageType.LossOfUse && since is { } from && coverage.LimitMonths is { } months)
            {
                var end = from.AddMonths(months);
                foreach (var line in evaluation.LineItems.Where(l => l.ExpenseDate is { } d && d > end))
                {
                    warnings.Add($"\"{line.Description}\" ({line.ExpenseDate:MMM d, yyyy}) is after the {months} months Loss of Use covers since {from:MMM d, yyyy}.");
                }
            }
        }
        var payNow = current.Sum(e => e.PayableAmount ?? 0m);
        var heldBack = current.Sum(e => e.HeldBackAmount ?? 0m);
        return new HomeEvaluationSummary(await HomeDeductibleAsync(claim), payNow, heldBack, payNow + heldBack, lifespans, warnings, since);
    }

    // The claim's one deductible: the policy's Dwelling deductible (the policy's own if none).
    private async Task<decimal> HomeDeductibleAsync(Claim claim)
    {
        var dwelling = await _context.PolicyCoverages.AsNoTracking()
            .Where(c => c.PolicyId == claim.PolicyId && c.CoverageType == CoverageType.Dwelling)
            .Select(c => c.Deductible).FirstOrDefaultAsync();
        return dwelling ?? await _context.Policies.Where(p => p.Id == claim.PolicyId).Select(p => p.Deductible).FirstOrDefaultAsync();
    }

    // Recalculates the changed evaluations; for a home claim, then splits the one deductible over all
    // current evaluations and works out pay now / held back for each.
    private async Task RecalculateAsync(IClaimEvaluation rules, Claim claim, IEnumerable<ClaimEvaluation> changed)
    {
        var list = changed.ToList();
        var value = await rules.InsuredValueAsync(claim);
        foreach (var evaluation in list)
        {
            Recalculate(rules, evaluation, evaluation.ClaimCoverage, value);
        }
        if (!IsHome(rules)) return;

        var saved = await _context.ClaimEvaluations
            .Include(e => e.ClaimCoverage).ThenInclude(cc => cc.PolicyCoverage)
            .Where(e => e.ClaimId == claim.Id)
            .ToListAsync();
        var current = CurrentVersions(saved.Concat(list.Where(e => !saved.Contains(e))));
        var money = HomeValuation.Allocate(
            current.Select(e => (e.ClaimCoverage.PolicyCoverage, e.SupportedLossAmount, e.DepreciationTotal ?? 0m)),
            await HomeDeductibleAsync(claim));
        foreach (var evaluation in current.Where(e => e.Status == EvaluationStatus.Draft))
        {
            var m = money.First(x => x.Type == evaluation.ClaimCoverage.PolicyCoverage.CoverageType);
            evaluation.DeductibleApplied = m.Deductible;
            evaluation.AfterDeductible = m.WorthToday - m.Deductible;
            evaluation.LimitApplied = m.LimitApplied;
            evaluation.PayableAmount = m.PayNow;
            evaluation.HeldBackAmount = m.HeldBack;
        }
    }

    // One earlier (or the current) version with its lines, for history. Null when the
    // version is not on this claim.
    public async Task<CoverageEvaluationDto?> GetVersionAsync(Claim claim, int evaluationId)
    {
        var evaluation = await _context.ClaimEvaluations.AsNoTracking()
            .Include(e => e.LineItems)
            .Include(e => e.ClaimCoverage).ThenInclude(cc => cc.PolicyCoverage)
            .FirstOrDefaultAsync(e => e.Id == evaluationId && e.ClaimId == claim.Id);
        return evaluation is null ? null : ToEvaluationDto(evaluation, evaluation.ClaimCoverage.PolicyCoverage);
    }

    // The adjuster's judgment that new evidence makes the finalized evaluation out of date
    // (Evaluation design §19). The version is kept for history but can no longer support a
    // Decision; the claim-level totals are cleared until a revision is finalized.
    public async Task<EvaluationSaveResult> MarkStaleAsync(Claim claim, MarkEvaluationStaleRequest request)
    {
        var editError = CheckCanEdit(claim);
        if (editError is not null)
        {
            return EvaluationSaveResult.Fail(editError);
        }
        var reason = request.Reason?.Trim();
        if (string.IsNullOrEmpty(reason))
        {
            return EvaluationSaveResult.Fail("A reason is required to mark the evaluation out of date.");
        }

        var current = CurrentVersions(await _context.ClaimEvaluations
            .Include(e => e.ClaimCoverage)
            .Where(e => e.ClaimId == claim.Id)
            .ToListAsync());
        var finalized = current.Where(e => e.Status == EvaluationStatus.Finalized).ToList();
        if (finalized.Count == 0)
        {
            return EvaluationSaveResult.Fail("Only a finalized evaluation can be marked out of date.");
        }

        var now = DateTime.UtcNow;
        foreach (var evaluation in finalized)
        {
            evaluation.Status = EvaluationStatus.Stale;
            evaluation.StaleAt = now;
            evaluation.StaleReason = reason;

            var coverage = evaluation.ClaimCoverage;
            coverage.VerifiedEstimateAmount = null;
            coverage.SupportedLossAmount = null;
            coverage.PayableAmount = null;
            coverage.ReductionReason = null;

            LogEvaluation(ActivityAction.EvaluationMarkedStale, claim, evaluation,
                previousState: "Finalized", newState: "Out of date", reason: reason);
        }

        claim.EvaluationCompletedAt = null;
        claim.PayableAmount = null;
        claim.HeldBackAmount = null;
        await _context.SaveChangesAsync();

        return EvaluationSaveResult.Ok(await GetAsync(claim));
    }

    // Starts the next version from an out-of-date one: its lines are copied into a new
    // Draft (so replaced items are edited or removed, never counted twice) and the old
    // version becomes Superseded. Nothing is deleted.
    public async Task<EvaluationSaveResult> ReviseAsync(Claim claim, int employeeId)
    {
        var rules = await RulesAsync(claim);
        var editError = CheckCanEdit(claim);
        if (editError is not null)
        {
            return EvaluationSaveResult.Fail(editError);
        }

        var current = CurrentVersions(await _context.ClaimEvaluations
            .Include(e => e.LineItems)
            .Include(e => e.ClaimCoverage).ThenInclude(cc => cc.PolicyCoverage)
            .Where(e => e.ClaimId == claim.Id)
            .ToListAsync());
        var stale = current.Where(e => e.Status == EvaluationStatus.Stale).ToList();
        if (stale.Count == 0)
        {
            return EvaluationSaveResult.Fail("Mark the evaluation out of date before starting a revision.");
        }

        var now = DateTime.UtcNow;
        var revisions = new List<ClaimEvaluation>();
        foreach (var previous in stale)
        {
            previous.Status = EvaluationStatus.Superseded;

            var revision = new ClaimEvaluation
            {
                ClaimId = claim.Id,
                ClaimCoverageId = previous.ClaimCoverageId,
                ClaimCoverage = previous.ClaimCoverage,
                Version = previous.Version + 1,
                CreatedByEmployeeId = employeeId,
                CreatedAt = now,
            };
            foreach (var line in previous.LineItems.OrderBy(l => l.Id))
            {
                revision.LineItems.Add(new EvaluationLineItem
                {
                    SourceClaimDocumentId = line.SourceClaimDocumentId,
                    SourceDocumentAnalysisId = line.SourceDocumentAnalysisId,
                    Description = line.Description,
                    RepairCategory = line.RepairCategory,
                    EstimatedAmount = line.EstimatedAmount,
                    BenchmarkAmount = line.BenchmarkAmount,
                    SystemSuggestedAmount = line.SystemSuggestedAmount,
                    Status = line.Status,
                    SupportedAmount = line.SupportedAmount,
                    Reason = line.Reason,
                    IsOverride = line.IsOverride,
                    OverrideReason = line.OverrideReason,
                    ItemLifespanId = line.ItemLifespanId,
                    AgeYears = line.AgeYears,
                    LifespanYears = line.LifespanYears,
                    WearPercent = line.WearPercent,
                    WearOverrideReason = line.WearOverrideReason,
                    ExpenseDate = line.ExpenseDate,
                    CreatedAt = now,
                    UpdatedAt = now,
                });
            }
            revisions.Add(revision);
            _context.ClaimEvaluations.Add(revision);

            LogEvaluation(ActivityAction.EvaluationRevised, claim, revision,
                previousState: $"v{previous.Version} Superseded", newState: $"draft started from v{previous.Version}");
        }
        await RecalculateAsync(rules, claim, revisions);

        await _context.SaveChangesAsync();
        return EvaluationSaveResult.Ok(await GetAsync(claim));
    }

    // Approval may rely only on a finalized, current evaluation for every evaluable coverage.
    public async Task<bool> IsFinalizedAndCurrentAsync(Claim claim)
    {
        // Families without evaluation rules yet have no finalized evaluation to approve on.
        var product = claim.Policy?.ProductLine
            ?? await _context.Policies.Where(p => p.Id == claim.PolicyId).Select(p => p.ProductLine).FirstAsync();
        if (BusinessNumbers.FamilyOf(product) is not (ProductFamily.Auto or ProductFamily.Property))
        {
            return false;
        }
        var rules = await RulesAsync(claim);
        if (claim.EvaluationCompletedAt is null)
        {
            return false;
        }

        var evaluableIds = (await LoadClaimCoveragesAsync(claim.Id)).Where(cc => IsEvaluable(rules, cc)).Select(cc => cc.Id).ToList();
        var current = CurrentVersions(await _context.ClaimEvaluations.AsNoTracking()
            .Where(e => e.ClaimId == claim.Id).ToListAsync());

        return evaluableIds.Count > 0
            && evaluableIds.All(id => current.Any(e => e.ClaimCoverageId == id && e.Status == EvaluationStatus.Finalized));
    }

    // Finalizes the current draft of every evaluable coverage at once and writes the
    // server-computed totals onto ClaimCoverage and Claim, which the Decision step consumes.
    public async Task<EvaluationSaveResult> FinalizeAsync(Claim claim, FinalizeEvaluationRequest request, int employeeId)
    {
        var coverages = await _context.ClaimCoverages
            .Include(cc => cc.PolicyCoverage)
            .Where(cc => cc.ClaimId == claim.Id)
            .ToListAsync();
        var rules = await RulesAsync(claim);
        var evaluable = coverages.Where(cc => IsEvaluable(rules, cc)).ToList();
        var vehicleValue = await rules.InsuredValueAsync(claim);
        var current = CurrentVersions(await _context.ClaimEvaluations
            .Include(e => e.LineItems)
            .Where(e => e.ClaimId == claim.Id)
            .ToListAsync());

        var blockers = await GetFinalizeBlockersAsync(rules, claim, evaluable, current, vehicleValue);
        if (blockers.Count > 0)
        {
            return EvaluationSaveResult.Fail(string.Join(" ", blockers));
        }

        // The evaluations' coverages are the tracked ones loaded above (with their PolicyCoverage).
        var toFinalize = evaluable.Select(coverage => current.Single(e => e.ClaimCoverageId == coverage.Id)).ToList();
        await RecalculateAsync(rules, claim, toFinalize);

        var now = DateTime.UtcNow;
        decimal total = 0m;
        decimal heldBack = 0m;
        foreach (var coverage in evaluable)
        {
            var evaluation = current.Single(e => e.ClaimCoverageId == coverage.Id);
            heldBack += evaluation.HeldBackAmount ?? 0m;

            evaluation.Status = EvaluationStatus.Finalized;
            evaluation.FinalizedAt = now;
            evaluation.FinalizedByEmployeeId = employeeId;

            coverage.VerifiedEstimateAmount = evaluation.EstimateTotal;
            coverage.SupportedLossAmount = evaluation.SupportedLossAmount;
            coverage.PayableAmount = evaluation.PayableAmount;
            coverage.ReductionReason = HasReductions(evaluation) ? CustomerReductionSummary : null;
            total += evaluation.PayableAmount ?? 0m;

            LogEvaluation(ActivityAction.EvaluationFinalized, claim, evaluation,
                newState: $"{coverage.PolicyCoverage.CoverageType} finalized: supported {evaluation.SupportedLossAmount:0.00}, payable {evaluation.PayableAmount:0.00}");
        }

        claim.PayableAmount = total;
        claim.EvaluationCompletedAt = now;
        if (IsHome(rules))
        {
            // Two pots from here on: paid now (ACV) and held back until the repair. A reserve set before
            // LOB Phase 4c sits in the Loss pot and moves across.
            claim.HeldBackAmount = heldBack;
            await ClaimLedger.SetReserveToAsync(_context, claim, 0m, ClaimLedger.Today, employeeId, "Evaluation finalized", ReserveBucket.Loss);
            await ClaimLedger.SetReserveToAsync(_context, claim, total, ClaimLedger.Today, employeeId, "Evaluation finalized: paid now", ReserveBucket.ACV);
            await ClaimLedger.SetReserveToAsync(_context, claim, heldBack, ClaimLedger.Today, employeeId, "Evaluation finalized: held back until the repair", ReserveBucket.RecoverableDepreciation);
        }
        else
        {
            await ClaimLedger.SetReserveToAsync(_context, claim, total, ClaimLedger.Today, employeeId, "Evaluation finalized");
        }

        if (!string.IsNullOrWhiteSpace(request.EvaluationNote))
        {
            _context.ClaimNotes.Add(new ClaimNote
            {
                ClaimId = claim.Id,
                EmployeeId = employeeId,
                Text = $"Evaluation note: {request.EvaluationNote.Trim()}",
            });
        }

        await _context.SaveChangesAsync();
        return EvaluationSaveResult.Ok(await GetAsync(claim));
    }

    // Everything that must be true before finalizing (Evaluation design §4, §11, §15).
    // Shown on GET so the adjuster sees why Finalize is unavailable.
    private async Task<List<string>> GetFinalizeBlockersAsync(
        IClaimEvaluation rules, Claim claim, List<ClaimCoverage> evaluable, List<ClaimEvaluation> current, decimal insuredValue)
    {
        var blockers = new List<string>();
        var editError = CheckCanEdit(claim);
        if (editError is not null)
        {
            blockers.Add(editError);
        }
        if (evaluable.Count == 0)
        {
            blockers.Add(rules.NothingEvaluableReason);
            return blockers;
        }

        var documents = await _context.ClaimDocuments.AsNoTracking()
            .Where(d => d.ClaimId == claim.Id)
            .Select(d => new { d.DocumentType, d.ReviewStatus })
            .ToListAsync();
        // Homes: a contractor's estimate is needed for building damage; belongings and Loss of Use are
        // valued from the adjuster's list and receipts.
        var needsEstimate = !IsHome(rules)
            || evaluable.Any(cc => cc.PolicyCoverage.CoverageType is CoverageType.Dwelling or CoverageType.OtherStructures);
        if (needsEstimate && !documents.Any(d => d.DocumentType == ClaimDocumentType.RepairEstimate))
        {
            blockers.Add(IsHome(rules)
                ? "A contractor's estimate (Repair Estimate document) is required before finalizing."
                : "A Repair Estimate document is required before finalizing.");
        }
        var pending = documents.Count(d => d.ReviewStatus == DocumentReviewStatus.PendingReview);
        if (pending > 0)
        {
            blockers.Add($"{pending} document(s) not yet reviewed.");
        }
        var needsAttention = documents.Count(d => d.ReviewStatus == DocumentReviewStatus.NeedsAttention);
        if (needsAttention > 0)
        {
            blockers.Add($"{needsAttention} document(s) need attention.");
        }
        var openRequests = await _context.InformationRequests
            .CountAsync(r => r.ClaimId == claim.Id && r.Status == InformationRequestStatus.Open);
        if (openRequests > 0)
        {
            blockers.Add($"{openRequests} information request(s) are still open.");
        }

        foreach (var coverage in evaluable.OrderBy(cc => cc.PolicyCoverage.CoverageType))
        {
            var type = coverage.PolicyCoverage.CoverageType;
            var evaluation = current.FirstOrDefault(e => e.ClaimCoverageId == coverage.Id);
            if (evaluation is null || evaluation.LineItems.Count == 0)
            {
                blockers.Add(IsHome(rules) ? $"Add the items for {CoverageComponents.Label(type)}." : $"Add the repair lines for {type}.");
                continue;
            }
            if (evaluation.Status == EvaluationStatus.Finalized)
            {
                blockers.Add($"The {type} evaluation is already finalized.");
                continue;
            }
            if (evaluation.Status != EvaluationStatus.Draft)
            {
                blockers.Add($"The {type} evaluation is {evaluation.Status}; start a revision.");
                continue;
            }
            var needsReview = evaluation.LineItems.Count(l => l.Status == EvaluationLineStatus.NeedsReview);
            if (needsReview > 0)
            {
                blockers.Add($"{needsReview} {type} line(s) still Needs Review.");
            }
            if (rules.IsPotentialTotalLoss(evaluation.LineItems.Sum(l => l.SupportedAmount ?? 0m), insuredValue))
            {
                blockers.Add(rules.TotalLossBlocker(insuredValue));
            }
        }

        return blockers;
    }

    // Partial approval: some reported damage was reduced or not supported. A line capped
    // at the benchmark is normal support, not a reduction (Policy/Vehicle rules §15).
    private static bool HasReductions(ClaimEvaluation evaluation) =>
        evaluation.LineItems.Any(l => l.Status is EvaluationLineStatus.Reduced or EvaluationLineStatus.Unsupported);

    private static List<ClaimEvaluation> CurrentVersions(IEnumerable<ClaimEvaluation> evaluations) =>
        evaluations
            .GroupBy(e => e.ClaimCoverageId)
            .Select(g => g.OrderByDescending(e => e.Version).First())
            .ToList();

    public async Task<EvaluationSaveResult> AddLineAsync(Claim claim, EvaluationLineRequest request, int employeeId)
    {
        var rules = await RulesAsync(claim);
        var editError = CheckCanEdit(claim);
        if (editError is not null)
        {
            return EvaluationSaveResult.Fail(editError);
        }

        var (coverage, coverageError) = await ResolveCoverageAsync(claim, request.ClaimCoverageId);
        if (coverage is null)
        {
            return EvaluationSaveResult.Fail(coverageError!);
        }

        var evaluation = await LoadCurrentAsync(coverage.Id);
        if (evaluation is not null && evaluation.Status != EvaluationStatus.Draft)
        {
            return EvaluationSaveResult.Fail($"This evaluation is {evaluation.Status}; start a revision to change it.");
        }

        var line = new EvaluationLineItem();
        var lineError = await ApplyLineAsync(claim, line, request, coverage);
        if (lineError is not null)
        {
            return EvaluationSaveResult.Fail(lineError);
        }

        // The draft is created with its first valid line, in the same save as its audit rows.
        if (evaluation is null)
        {
            evaluation = new ClaimEvaluation
            {
                ClaimId = claim.Id,
                ClaimCoverageId = coverage.Id,
                ClaimCoverage = coverage,
                Version = 1,
                CreatedByEmployeeId = employeeId,
            };
            _context.ClaimEvaluations.Add(evaluation);
            LogEvaluation(ActivityAction.EvaluationCreated, claim, evaluation,
                newState: $"{coverage.PolicyCoverage.CoverageType} evaluation created");
        }

        evaluation.LineItems.Add(line);
        evaluation.ClaimCoverage ??= coverage;
        await RecalculateAsync(rules, claim, new[] { evaluation });
        LogLineReviewed(claim, evaluation, line, previous: null);
        await _context.SaveChangesAsync();

        return EvaluationSaveResult.Ok(await GetAsync(claim));
    }

    public async Task<EvaluationSaveResult> UpdateLineAsync(Claim claim, int lineId, EvaluationLineRequest request)
    {
        var rules = await RulesAsync(claim);
        var editError = CheckCanEdit(claim);
        if (editError is not null)
        {
            return EvaluationSaveResult.Fail(editError);
        }

        var (evaluation, line, loadError) = await LoadDraftLineAsync(claim, lineId);
        if (loadError is not null)
        {
            return loadError;
        }

        var previous = Summarize(line!);
        var lineError = await ApplyLineAsync(claim, line!, request, evaluation!.ClaimCoverage);
        if (lineError is not null)
        {
            return EvaluationSaveResult.Fail(lineError);
        }

        line!.UpdatedAt = DateTime.UtcNow;
        await RecalculateAsync(rules, claim, new[] { evaluation! });
        LogLineReviewed(claim, evaluation, line, previous);
        await _context.SaveChangesAsync();

        return EvaluationSaveResult.Ok(await GetAsync(claim));
    }

    public async Task<EvaluationSaveResult> DeleteLineAsync(Claim claim, int lineId)
    {
        var rules = await RulesAsync(claim);
        var editError = CheckCanEdit(claim);
        if (editError is not null)
        {
            return EvaluationSaveResult.Fail(editError);
        }

        var (evaluation, line, loadError) = await LoadDraftLineAsync(claim, lineId);
        if (loadError is not null)
        {
            return loadError;
        }

        evaluation!.LineItems.Remove(line!);
        _context.EvaluationLineItems.Remove(line!);
        await RecalculateAsync(rules, claim, new[] { evaluation });
        LogEvaluation(ActivityAction.EvaluationLineReviewed, claim, evaluation,
            previousState: Summarize(line!), newState: "Line removed");
        await _context.SaveChangesAsync();

        return EvaluationSaveResult.Ok(await GetAsync(claim));
    }

    // Adds the lines of a confirmed AI estimate analysis as Needs review drafts, in one save. The
    // server snapshots benchmarks and suggestions exactly as for a line typed by hand; the adjuster
    // still decides every line. Lines the AI read without a positive amount are left out.
    public async Task<EvaluationSaveResult> AddAnalyzedLinesAsync(Claim claim, int? claimCoverageId, int analysisId,
        int sourceDocumentId, IReadOnlyList<ExtractedRepairLine> lines, int employeeId)
    {
        var rules = await RulesAsync(claim);
        var editError = CheckCanEdit(claim);
        if (editError is not null)
        {
            return EvaluationSaveResult.Fail(editError);
        }

        var (coverage, coverageError) = await ResolveCoverageAsync(claim, claimCoverageId);
        if (coverage is null)
        {
            return EvaluationSaveResult.Fail(coverageError!);
        }

        var evaluation = await LoadCurrentAsync(coverage.Id);
        if (evaluation is not null && evaluation.Status != EvaluationStatus.Draft)
        {
            return EvaluationSaveResult.Fail($"This evaluation is {evaluation.Status}; start a revision to change it.");
        }

        var newLines = new List<EvaluationLineItem>();
        foreach (var extracted in lines.Where(l => l.Amount > 0m))
        {
            var line = new EvaluationLineItem { SourceDocumentAnalysisId = analysisId };
            var lineError = await ApplyLineAsync(claim, line, new EvaluationLineRequest(
                coverage.Id, extracted.Description, extracted.Category, extracted.Amount,
                EvaluationLineStatus.NeedsReview, null, null, null, sourceDocumentId), coverage);
            if (lineError is not null)
            {
                return EvaluationSaveResult.Fail($"\"{extracted.Description}\": {lineError}");
            }
            newLines.Add(line);
        }

        if (newLines.Count == 0)
        {
            return EvaluationSaveResult.Fail("The analysis has no repair lines with an amount to add.");
        }

        if (evaluation is null)
        {
            evaluation = new ClaimEvaluation
            {
                ClaimId = claim.Id,
                ClaimCoverageId = coverage.Id,
                ClaimCoverage = coverage,
                Version = 1,
                CreatedByEmployeeId = employeeId,
            };
            _context.ClaimEvaluations.Add(evaluation);
            LogEvaluation(ActivityAction.EvaluationCreated, claim, evaluation,
                newState: $"{coverage.PolicyCoverage.CoverageType} evaluation created");
        }

        foreach (var line in newLines)
        {
            evaluation.LineItems.Add(line);
        }
        evaluation.ClaimCoverage ??= coverage;
        await RecalculateAsync(rules, claim, new[] { evaluation });
        LogEvaluation(ActivityAction.AiFindingsAppliedToEvaluation, claim, evaluation,
            newState: $"{newLines.Count} repair lines added from the estimate analysis (Needs review)");
        await _context.SaveChangesAsync();

        return EvaluationSaveResult.Ok(await GetAsync(claim));
    }

    // The adjuster's one-click decision: every remaining Needs review line that has a company
    // benchmark becomes Supported at the suggested amount. Lines without a benchmark stay Needs
    // review, because supporting them needs an override reason.
    public async Task<EvaluationSaveResult> AcceptSuggestedAsync(Claim claim)
    {
        var rules = await RulesAsync(claim);
        var editError = CheckCanEdit(claim);
        if (editError is not null)
        {
            return EvaluationSaveResult.Fail(editError);
        }

        var drafts = CurrentVersions(await _context.ClaimEvaluations
                .Include(e => e.LineItems)
                .Include(e => e.ClaimCoverage).ThenInclude(cc => cc.PolicyCoverage)
                .Where(e => e.ClaimId == claim.Id)
                .ToListAsync())
            .Where(e => e.Status == EvaluationStatus.Draft)
            .ToList();

        var accepted = 0;
        foreach (var evaluation in drafts)
        {
            foreach (var line in evaluation.LineItems.Where(l => l.Status == EvaluationLineStatus.NeedsReview && l.SystemSuggestedAmount is not null))
            {
                var previous = Summarize(line);
                line.Status = EvaluationLineStatus.Supported;
                line.SupportedAmount = line.SystemSuggestedAmount;
                line.IsOverride = false;
                line.OverrideReason = null;
                line.Reason = null;
                line.UpdatedAt = DateTime.UtcNow;
                LogLineReviewed(claim, evaluation, line, previous);
                accepted++;
            }
        }
        await RecalculateAsync(rules, claim, drafts);

        if (accepted == 0)
        {
            return EvaluationSaveResult.Fail("No Needs review line with a company benchmark to accept.");
        }

        await _context.SaveChangesAsync();
        return EvaluationSaveResult.Ok(await GetAsync(claim));
    }

    private async Task<(ClaimCoverage? Coverage, string? Error)> ResolveCoverageAsync(Claim claim, int? requestedId)
    {
        var rules = await RulesAsync(claim);
        var evaluable = (await _context.ClaimCoverages
                .Include(cc => cc.PolicyCoverage)
                .Where(cc => cc.ClaimId == claim.Id)
                .ToListAsync())
            .Where(cc => IsEvaluable(rules, cc))
            .ToList();

        if (requestedId is not null)
        {
            var chosen = evaluable.FirstOrDefault(cc => cc.Id == requestedId);
            return chosen is null
                ? (null, IsHome(rules)
                    ? "That coverage can't be evaluated on this claim."
                    : "That coverage is not an evaluable coverage on this claim (Collision/Comprehensive only).")
                : (chosen, null);
        }

        return evaluable.Count switch
        {
            0 => (null, rules.NothingEvaluableReason),
            > 1 => (null, IsHome(rules) ? "Choose which coverage this item belongs to." : "Choose which coverage this repair line belongs to."),
            _ => (evaluable[0], null),
        };
    }

    private static string? CheckCanEdit(Claim claim)
    {
        if (claim.Status != ClaimStatus.UnderReview)
        {
            return "The claim must be Under Review to edit the evaluation.";
        }
        if (claim.VerificationCompletedAt is null)
        {
            return "Complete verification before evaluating the loss.";
        }
        return null;
    }

    private Task<ClaimEvaluation?> LoadCurrentAsync(int claimCoverageId) =>
        _context.ClaimEvaluations
            .Include(e => e.LineItems)
            .Where(e => e.ClaimCoverageId == claimCoverageId)
            .OrderByDescending(e => e.Version)
            .FirstOrDefaultAsync();

    private async Task<(ClaimEvaluation?, EvaluationLineItem?, EvaluationSaveResult?)> LoadDraftLineAsync(Claim claim, int lineId)
    {
        var line = await _context.EvaluationLineItems
            .Include(l => l.ClaimEvaluation).ThenInclude(e => e.LineItems)
            .Include(l => l.ClaimEvaluation).ThenInclude(e => e.ClaimCoverage).ThenInclude(cc => cc.PolicyCoverage)
            .FirstOrDefaultAsync(l => l.Id == lineId && l.ClaimEvaluation.ClaimId == claim.Id);
        if (line is null)
        {
            return (null, null, EvaluationSaveResult.NotFound());
        }

        var evaluation = line.ClaimEvaluation;
        var latestVersion = await _context.ClaimEvaluations
            .Where(e => e.ClaimCoverageId == evaluation.ClaimCoverageId)
            .MaxAsync(e => e.Version);
        if (evaluation.Status != EvaluationStatus.Draft || evaluation.Version != latestVersion)
        {
            return (null, null, EvaluationSaveResult.Fail($"This evaluation is {evaluation.Status}; start a revision to change it."));
        }

        return (evaluation, line, null);
    }

    // Validates the adjuster's input and writes it onto the line, with the benchmark and
    // suggestion taken from the backend (Evaluation design §10–§12, Policy/Vehicle rules §13).
    private async Task<string?> ApplyLineAsync(Claim claim, EvaluationLineItem line, EvaluationLineRequest request, ClaimCoverage coverage)
    {
        var rules = await RulesAsync(claim);
        var description = request.Description?.Trim();
        if (string.IsNullOrEmpty(description))
        {
            return IsHome(rules) ? "Describe the item." : "A repair description is required.";
        }
        var home = IsHome(rules) ? await HomeLineAsync(request, coverage.PolicyCoverage.CoverageType) : null;
        if (home?.Error is { } homeError)
        {
            return homeError;
        }
        if (request.EstimatedAmount <= 0)
        {
            return "The estimated amount must be greater than zero.";
        }
        if (request.SourceClaimDocumentId is not null
            && !await _context.ClaimDocuments.AnyAsync(d => d.Id == request.SourceClaimDocumentId && d.ClaimId == claim.Id))
        {
            return "The source document is not on this claim.";
        }

        decimal? benchmark = await rules.BenchmarkAsync(claim, request.RepairCategory);
        // A home item has no benchmark: the replacement cost on the estimate is the suggestion.
        decimal? suggested = home is not null ? request.EstimatedAmount
            : benchmark is null ? null : Math.Min(request.EstimatedAmount, benchmark.Value);

        var reason = string.IsNullOrWhiteSpace(request.Reason) ? null : request.Reason.Trim();
        var overrideReason = string.IsNullOrWhiteSpace(request.OverrideReason) ? null : request.OverrideReason.Trim();
        decimal? supported;

        switch (request.Status)
        {
            case EvaluationLineStatus.NeedsReview:
                supported = null;
                break;

            case EvaluationLineStatus.Unsupported:
                if (request.SupportedAmount is not null and not 0m)
                {
                    return "An unsupported item must have a supported amount of $0.";
                }
                if (reason is null)
                {
                    return "A reason is required for an unsupported item.";
                }
                supported = 0m;
                break;

            case EvaluationLineStatus.Supported:
                supported = request.SupportedAmount ?? suggested;
                if (supported is null)
                {
                    return "Enter the supported amount — this item has no company benchmark.";
                }
                if (suggested is not null && supported < suggested)
                {
                    return $"The supported amount is below the system suggestion ({suggested:0.00}); mark the line Reduced and give a reason.";
                }
                break;

            case EvaluationLineStatus.Reduced:
                supported = request.SupportedAmount;
                if (supported is null)
                {
                    return "Enter the reduced supported amount.";
                }
                if (reason is null)
                {
                    return "A reason is required for a reduced item.";
                }
                if (supported <= 0m)
                {
                    return "A reduced amount must be greater than $0; mark the line Unsupported instead.";
                }
                var normal = suggested ?? request.EstimatedAmount;
                if (supported >= normal)
                {
                    return suggested is not null && suggested < request.EstimatedAmount
                        ? $"ClaimSphere already caps this line at the {suggested:0.00} benchmark. Choose Supported to accept that amount; use Reduced only to support less."
                        : $"A reduced amount must be below {(suggested is null ? "the estimate" : "the suggested amount")} ({normal:0.00}). Choose Supported to accept the full amount.";
                }
                break;

            default:
                return "Unknown line status.";
        }

        if (supported < 0m)
        {
            return "The supported amount cannot be negative.";
        }
        if (supported > request.EstimatedAmount)
        {
            return "The supported amount cannot exceed the estimated amount.";
        }

        var isOverride = request.Status is EvaluationLineStatus.Supported or EvaluationLineStatus.Reduced
            && supported != suggested;
        if (isOverride && request.Status == EvaluationLineStatus.Supported && overrideReason is null)
        {
            return suggested is null
                ? "An override reason is required to support an item with no company benchmark."
                : "An override reason is required when the supported amount differs from the system suggestion.";
        }

        line.SourceClaimDocumentId = request.SourceClaimDocumentId;
        line.Description = description;
        line.RepairCategory = request.RepairCategory;
        line.EstimatedAmount = request.EstimatedAmount;
        line.BenchmarkAmount = benchmark;
        line.SystemSuggestedAmount = suggested;
        line.Status = request.Status;
        line.SupportedAmount = supported;
        line.Reason = reason;
        line.IsOverride = isOverride;
        line.OverrideReason = isOverride && request.Status == EvaluationLineStatus.Supported ? overrideReason : null;
        if (home is not null)
        {
            line.RepairCategory = null;
            line.ItemLifespanId = home.ItemLifespanId;
            line.LifespanYears = home.LifespanYears;
            line.AgeYears = home.AgeYears;
            line.WearPercent = home.WearPercent;
            line.WearOverrideReason = home.WearOverrideReason;
            line.ExpenseDate = home.ExpenseDate;
        }
        return null;
    }

    private record HomeLine(string? Error, int? ItemLifespanId = null, int? LifespanYears = null, decimal? AgeYears = null,
        decimal WearPercent = 0m, string? WearOverrideReason = null, DateOnly? ExpenseDate = null);

    // A home item's kind, age and wear, or a Loss of Use expense's date (LOB Phase 4c).
    private async Task<HomeLine> HomeLineAsync(EvaluationLineRequest request, CoverageType coverageType)
    {
        if (HomeValuation.IsExpenseCoverage(coverageType))
        {
            return new HomeLine(null, ExpenseDate: request.ExpenseDate);
        }
        if (request.ItemLifespanId is null)
        {
            return new HomeLine("Choose the kind of item.");
        }
        var kind = await _context.ItemLifespans.AsNoTracking().FirstOrDefaultAsync(i => i.Id == request.ItemLifespanId);
        var group = coverageType == CoverageType.PersonalProperty ? CoverageType.PersonalProperty : CoverageType.Dwelling;
        if (kind is null || kind.ForCoverage != group)
        {
            return new HomeLine($"That kind of item doesn't belong to {CoverageComponents.Label(coverageType)}.");
        }
        var overrideReason = string.IsNullOrWhiteSpace(request.WearOverrideReason) ? null : request.WearOverrideReason.Trim();
        if (request.WearPercentOverride is { } chosen)
        {
            if (chosen is < 0m or > 100m)
            {
                return new HomeLine("The wear must be between 0% and 100%.");
            }
            if (overrideReason is null)
            {
                return new HomeLine("Explain why the wear is different (internal).");
            }
        }
        else if (kind.LifespanYears is not null && request.AgeYears is null)
        {
            return new HomeLine("Enter the item's age in years.");
        }
        if (request.AgeYears is < 0m or > 200m)
        {
            return new HomeLine("The age must be between 0 and 200 years.");
        }
        return new HomeLine(null, kind.Id, kind.LifespanYears, request.AgeYears,
            HomeValuation.WearPercent(kind.LifespanYears, request.AgeYears, request.WearPercentOverride),
            request.WearPercentOverride is null ? null : overrideReason);
    }

    // Supported loss is the sum of confirmed line amounts; Needs Review lines count as $0
    // until they are decided (they also block finalization).
    private static void Recalculate(IClaimEvaluation rules, ClaimEvaluation evaluation, ClaimCoverage coverage, decimal vehicleValue)
    {
        evaluation.EstimateTotal = evaluation.LineItems.Sum(l => l.EstimatedAmount);
        evaluation.SupportedLossAmount = evaluation.LineItems.Sum(l => l.SupportedAmount ?? 0m);
        if (IsHome(rules))
        {
            // Wear and worth today per item, on the supported replacement cost. Pay now and held back are
            // set by RecalculateAsync, which splits the claim's one deductible over all coverages.
            foreach (var line in evaluation.LineItems)
            {
                var basis = line.SupportedAmount ?? 0m;
                line.Depreciation = HomeValuation.Money(basis * (line.WearPercent ?? 0m) / 100m);
                line.ActualCashValue = basis - line.Depreciation;
            }
            evaluation.DepreciationTotal = evaluation.LineItems.Sum(l => l.Depreciation ?? 0m);
            evaluation.ActualCashValueTotal = evaluation.LineItems.Sum(l => l.ActualCashValue ?? 0m);
            evaluation.IsPotentialTotalLoss = false;
            return;
        }

        var calculation = rules.Payable(evaluation.SupportedLossAmount, coverage.PolicyCoverage);
        evaluation.AfterDeductible = calculation.AfterDeductible;
        evaluation.LimitApplied = calculation.LimitApplied;
        evaluation.PayableAmount = calculation.Payable;
        evaluation.IsPotentialTotalLoss = rules.IsPotentialTotalLoss(evaluation.SupportedLossAmount, vehicleValue);
    }


    private void LogLineReviewed(Claim claim, ClaimEvaluation evaluation, EvaluationLineItem line, string? previous)
    {
        LogEvaluation(ActivityAction.EvaluationLineReviewed, claim, evaluation,
            previousState: previous, newState: Summarize(line), reason: line.Reason);

        if (line.IsOverride && line.Status == EvaluationLineStatus.Supported)
        {
            LogEvaluation(ActivityAction.EvaluationOverrideRecorded, claim, evaluation,
                newState: $"{line.Description}: supported {line.SupportedAmount:0.00}, suggested {(line.SystemSuggestedAmount is null ? "none" : line.SystemSuggestedAmount.Value.ToString("0.00"))}",
                reason: line.OverrideReason);
        }
    }

    // Evaluation audit rows point at the ClaimCoverage and name the version, which together
    // identify the evaluation even before a new draft has an id — so each change and its
    // audit row are persisted by one SaveChangesAsync.
    private void LogEvaluation(ActivityAction action, Claim claim, ClaimEvaluation evaluation,
        string? previousState = null, string? newState = null, string? reason = null) =>
        _activityLogger.Log(action, claim.Id, nameof(ClaimCoverage), evaluation.ClaimCoverageId,
            previousState is null ? null : $"v{evaluation.Version} {previousState}",
            newState is null ? null : $"v{evaluation.Version} {newState}",
            reason);

    private static string Summarize(EvaluationLineItem line) =>
        $"{line.Description} ({line.RepairCategory?.ToString() ?? "Uncategorized"}): estimate {line.EstimatedAmount:0.00}, "
        + $"{line.Status}{(line.SupportedAmount is null ? "" : $" {line.SupportedAmount:0.00}")}";

    private Task<List<ClaimCoverage>> LoadClaimCoveragesAsync(int claimId) =>
        _context.ClaimCoverages
            .AsNoTracking()
            .Include(cc => cc.PolicyCoverage)
            .Where(cc => cc.ClaimId == claimId)
            .ToListAsync();

    // Whether the claim's family can evaluate this coverage (Auto: Collision/Comprehensive with a deductible and limit).
    private static bool IsEvaluable(IClaimEvaluation rules, ClaimCoverage coverage) => rules.IsEvaluable(coverage.PolicyCoverage);

    private static ClaimEvaluationResult BuildResult(
        IClaimEvaluation rules, Claim claim, List<ClaimCoverage> claimCoverages, EvaluationSubject subject, List<ClaimEvaluation> evaluations,
        List<string> finalizeBlockers, List<NewEvidenceDto> newEvidence, List<EvaluationVersionDto> versions,
        List<BenchmarkDto> benchmarks, HomeEvaluationSummary? home = null)
    {
        var rows = claimCoverages
            .OrderBy(cc => cc.PolicyCoverage.CoverageType)
            .Select(cc =>
            {
                var evaluable = IsEvaluable(rules, cc);
                PayableCalculation? calculation = evaluable && cc.SupportedLossAmount is not null
                    ? rules.Payable(cc.SupportedLossAmount.Value, cc.PolicyCoverage)
                    : null;

                return new CoverageEvaluationRow(
                    cc.Id,
                    cc.PolicyCoverage.CoverageType,
                    evaluable,
                    cc.PolicyCoverage.Deductible,
                    cc.PolicyCoverage.Limit,
                    cc.VerifiedEstimateAmount,
                    cc.SupportedLossAmount,
                    cc.ReductionReason,
                    calculation?.AfterDeductible,
                    calculation?.LimitApplied,
                    cc.PayableAmount,
                    IsHome(rules) ? evaluations.FirstOrDefault(e => e.ClaimCoverageId == cc.Id && e.Status == EvaluationStatus.Finalized)?.HeldBackAmount : null);
            })
            .ToList();

        var blockingReasons = new List<string>();
        if (claim.Status != ClaimStatus.UnderReview)
        {
            blockingReasons.Add("The claim must be Under Review to edit the evaluation.");
        }
        if (claim.VerificationCompletedAt is null)
        {
            blockingReasons.Add("Complete verification before evaluating the loss.");
        }
        if (!rows.Any(r => r.IsEvaluable))
        {
            blockingReasons.Add(rules.NothingEvaluableReason);
        }
        if (evaluations.Count > 0 && evaluations.All(e => e.Status != EvaluationStatus.Draft))
        {
            blockingReasons.Add("The evaluation is no longer a draft; start a revision to change it.");
        }

        var evaluationDtos = evaluations
            .Select(e => ToEvaluationDto(e, claimCoverages.First(cc => cc.Id == e.ClaimCoverageId).PolicyCoverage))
            .OrderBy(e => e.CoverageType)
            .ToList();

        return new ClaimEvaluationResult(
            claim.EstimatedLossAmount,
            rows,
            claim.PayableAmount,
            claim.EvaluationCompletedAt,
            blockingReasons.Count == 0,
            blockingReasons,
            DeriveDecisionType(claim, evaluations),
            subject.VehicleClass,
            subject.Value,
            evaluationDtos,
            finalizeBlockers.Count == 0,
            finalizeBlockers,
            newEvidence,
            versions,
            benchmarks,
            home);
    }

    private static CoverageEvaluationDto ToEvaluationDto(ClaimEvaluation e, PolicyCoverage coverage) => new(
        e.Id,
        e.ClaimCoverageId,
        coverage.CoverageType,
        e.Version,
        e.Status,
        e.EstimateTotal,
        e.SupportedLossAmount,
        coverage.Deductible,
        coverage.Limit,
        e.AfterDeductible,
        e.LimitApplied,
        e.PayableAmount,
        e.IsPotentialTotalLoss,
        e.LineItems.Count(l => l.Status == EvaluationLineStatus.NeedsReview),
        e.CreatedAt,
        e.FinalizedAt,
        e.StaleAt,
        e.StaleReason,
        e.LineItems.Count(l => CheckBenchmark(l) == BenchmarkCheck.Over),
        e.LineItems.Sum(l => OverBenchmarkBy(l) ?? 0m),
        e.LineItems.OrderBy(l => l.Id).Select(ToLineDto).ToList(),
        e.DepreciationTotal,
        e.ActualCashValueTotal,
        e.DeductibleApplied,
        e.HeldBackAmount,
        coverage.ExtendedReplacementPercent,
        coverage.SettlementBasis,
        coverage.LimitMonths);

    // The automatic benchmark check shown per line: compares the estimate with the benchmark
    // snapshotted on the line (the claim vehicle's class + the line's category).
    private static BenchmarkCheck CheckBenchmark(EvaluationLineItem line) =>
        line.BenchmarkAmount is null ? BenchmarkCheck.NoBenchmark
        : line.EstimatedAmount > line.BenchmarkAmount ? BenchmarkCheck.Over
        : BenchmarkCheck.Within;

    private static decimal? OverBenchmarkBy(EvaluationLineItem line) =>
        CheckBenchmark(line) == BenchmarkCheck.Over ? line.EstimatedAmount - line.BenchmarkAmount!.Value : null;

    private static EvaluationLineDto ToLineDto(EvaluationLineItem l) => new(
        l.Id,
        l.SourceClaimDocumentId,
        l.Description,
        l.RepairCategory,
        l.EstimatedAmount,
        l.BenchmarkAmount,
        l.SystemSuggestedAmount,
        CheckBenchmark(l),
        OverBenchmarkBy(l),
        l.Status,
        l.SupportedAmount,
        l.Reason,
        l.IsOverride,
        l.OverrideReason,
        l.UpdatedAt,
        l.SourceDocumentAnalysisId,
        l.ItemLifespanId,
        l.AgeYears,
        l.LifespanYears,
        l.WearPercent,
        l.ItemLifespanId is null ? null : HomeValuation.WearCapped(l.LifespanYears, l.AgeYears) && l.WearOverrideReason is null,
        l.WearOverrideReason,
        l.Depreciation,
        l.ActualCashValue,
        l.ExpenseDate);

    // Full vs Partial for an approval, from the finalized evaluations only (coverages V1
    // can't evaluate don't affect it): any Reduced or Unsupported line -> Partial. Null
    // until the evaluation is finalized.
    private static DecisionType? DeriveDecisionType(Claim claim, List<ClaimEvaluation> evaluations)
    {
        var finalized = evaluations.Where(e => e.Status == EvaluationStatus.Finalized).ToList();
        if (claim.EvaluationCompletedAt is null || finalized.Count == 0)
        {
            return null;
        }

        return finalized.Any(HasReductions) ? DecisionType.Partial : DecisionType.Full;
    }
}

// Deliberately has no amount fields: every total is computed from the lines on the server.
public record FinalizeEvaluationRequest(string? EvaluationNote);

public record MarkEvaluationStaleRequest(string? Reason);

// A document uploaded after the current evaluation was finalized — shown as a warning only.
public record NewEvidenceDto(int DocumentId, ClaimDocumentType DocumentType, string FileName, DateTime UploadedAt);

// One row of the version history (every version of every evaluable coverage, newest first).
public record EvaluationVersionDto(
    int Id,
    int ClaimCoverageId,
    int Version,
    EvaluationStatus Status,
    decimal SupportedLossAmount,
    decimal? PayableAmount,
    DateTime CreatedAt,
    DateTime? FinalizedAt,
    DateTime? StaleAt,
    string? StaleReason);

public record CoverageEvaluationRow(
    int ClaimCoverageId,
    CoverageType CoverageType,
    bool IsEvaluable,
    decimal? Deductible,
    decimal? Limit,
    decimal? VerifiedEstimateAmount,
    decimal? SupportedLossAmount,
    string? ReductionReason,
    decimal? AfterDeductible,
    bool? LimitApplied,
    decimal? PayableAmount,
    decimal? HeldBackAmount = null);

public record ClaimEvaluationResult(
    decimal? ReportedLossAmount,
    List<CoverageEvaluationRow> Coverages,
    decimal? TotalPayable,
    DateTime? EvaluationCompletedAt,
    bool CanEdit,
    List<string> BlockingReasons,
    DecisionType? DerivedDecisionType,
    VehicleClass VehicleClass,
    decimal VehicleValue,
    List<CoverageEvaluationDto> Evaluations,
    bool CanFinalize,
    List<string> FinalizeBlockers,
    List<NewEvidenceDto> NewEvidenceSinceFinalized,
    List<EvaluationVersionDto> Versions,
    List<BenchmarkDto> Benchmarks,
    HomeEvaluationSummary? Home = null);

// A home claim's evaluation (LOB Phase 4c): the one deductible, what is paid now and held back for the
// whole claim, the kinds of item with their lifespans, and warnings for the adjuster.
public record HomeEvaluationSummary(
    decimal Deductible,
    decimal PayNow,
    decimal HeldBack,
    decimal TotalIfRepaired,
    List<ItemLifespanDto> Lifespans,
    List<string> Warnings,
    DateOnly? StayedElsewhereSince);

public record ItemLifespanDto(int Id, string Name, CoverageType ForCoverage, int? LifespanYears);

public record BenchmarkDto(RepairCategory RepairCategory, decimal Amount);

// A repair line as the adjuster enters it. Benchmark, suggestion and override flag are never
// accepted from the client. ClaimCoverageId is needed only when a claim has more than one
// evaluable coverage.
public record EvaluationLineRequest(
    int? ClaimCoverageId,
    string? Description,
    RepairCategory? RepairCategory,
    decimal EstimatedAmount,
    EvaluationLineStatus Status,
    decimal? SupportedAmount,
    string? Reason,
    string? OverrideReason,
    int? SourceClaimDocumentId,
    // Home items (LOB Phase 4c): kind of item, age, the adjuster's own wear % with a reason; Loss of Use: the expense date.
    int? ItemLifespanId = null,
    decimal? AgeYears = null,
    decimal? WearPercentOverride = null,
    string? WearOverrideReason = null,
    DateOnly? ExpenseDate = null);

// Adjuster/admin view of the current evaluation version for one coverage.
public record CoverageEvaluationDto(
    int Id,
    int ClaimCoverageId,
    CoverageType CoverageType,
    int Version,
    EvaluationStatus Status,
    decimal EstimateTotal,
    decimal SupportedLossAmount,
    decimal? Deductible,
    decimal? Limit,
    decimal? AfterDeductible,
    bool? LimitApplied,
    decimal? PayableAmount,
    bool IsPotentialTotalLoss,
    int NeedsReviewCount,
    DateTime CreatedAt,
    DateTime? FinalizedAt,
    DateTime? StaleAt,
    string? StaleReason,
    int LinesOverBenchmark,
    decimal CappedByBenchmark,
    List<EvaluationLineDto> Lines,
    decimal? DepreciationTotal = null,
    decimal? ActualCashValueTotal = null,
    decimal? DeductibleApplied = null,
    decimal? HeldBackAmount = null,
    int? ExtendedReplacementPercent = null,
    SettlementBasis? SettlementBasis = null,
    int? LimitMonths = null);

// Result of comparing a line's estimate with its company benchmark (display only; the
// suggestion and payable are computed separately).
public enum BenchmarkCheck
{
    NoBenchmark,
    Within,
    Over
}

public record EvaluationLineDto(
    int Id,
    int? SourceClaimDocumentId,
    string Description,
    RepairCategory? RepairCategory,
    decimal EstimatedAmount,
    decimal? BenchmarkAmount,
    decimal? SystemSuggestedAmount,
    BenchmarkCheck BenchmarkCheck,
    decimal? OverBenchmarkBy,
    EvaluationLineStatus Status,
    decimal? SupportedAmount,
    string? Reason,
    bool IsOverride,
    string? OverrideReason,
    DateTime UpdatedAt,
    int? SourceDocumentAnalysisId,
    int? ItemLifespanId = null,
    decimal? AgeYears = null,
    int? LifespanYears = null,
    decimal? WearPercent = null,
    bool? WearCapped = null,
    string? WearOverrideReason = null,
    decimal? Depreciation = null,
    decimal? ActualCashValue = null,
    DateOnly? ExpenseDate = null);

public class EvaluationSaveResult
{
    public bool Success { get; private init; }
    public bool IsNotFound { get; private init; }
    public string? ErrorMessage { get; private init; }
    public ClaimEvaluationResult? Evaluation { get; private init; }

    public static EvaluationSaveResult Ok(ClaimEvaluationResult evaluation) => new() { Success = true, Evaluation = evaluation };
    public static EvaluationSaveResult Fail(string message) => new() { Success = false, ErrorMessage = message };
    public static EvaluationSaveResult NotFound() => new() { Success = false, IsNotFound = true, ErrorMessage = "Evaluation line not found." };
}
