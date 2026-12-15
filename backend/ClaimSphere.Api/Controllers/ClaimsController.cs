using ClaimSphere.Api.Services.ClaimMoney;
using ClaimSphere.Api.Data;
using ClaimSphere.Api.Helpers;
using ClaimSphere.Api.Models;
using ClaimSphere.Api.Services;
using ClaimSphere.Api.Services.Messages;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ClaimSphere.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize]
public class ClaimsController : ControllerBase
{
    private readonly ApplicationDbContext _context;
    private readonly AssignmentService _assignmentService;
    private readonly ClaimCreationService _claimCreationService;
    private readonly IActivityLogger _activityLogger;
    private readonly ClaimVerificationService _verificationService;
    private readonly ClaimEvaluationService _evaluationService;
    private readonly ClaimSettlementService _settlementService;

    public ClaimsController(
        ApplicationDbContext context,
        AssignmentService assignmentService,
        ClaimCreationService claimCreationService,
        IActivityLogger activityLogger,
        ClaimVerificationService verificationService,
        ClaimEvaluationService evaluationService,
        ClaimSettlementService settlementService)
    {
        _context = context;
        _assignmentService = assignmentService;
        _claimCreationService = claimCreationService;
        _activityLogger = activityLogger;
        _verificationService = verificationService;
        _evaluationService = evaluationService;
        _settlementService = settlementService;
    }

    // Customer messages, resolved per request (absent in unit tests).
    private CustomerNotifier? Notifier => HttpContext?.RequestServices?.GetService<CustomerNotifier>();

    [HttpGet]
    public async Task<IActionResult> GetClaims()
    {
        var query = _context.Claims
            .AsNoTracking()
            .Include(c => c.Customer)
            .Include(c => c.Policy)
            .Include(c => c.Auto!.Vehicle)
            .Include(c => c.Property!.InsuredProperty)
            .Include(c => c.ThirdPartyClaimant)
            .Include(c => c.Policy).ThenInclude(p => p.InsuredBusiness)
            .Include(c => c.AssignedEmployee)
            .Include(c => c.ClaimCoverages).ThenInclude(cc => cc.PolicyCoverage)
            .Include(c => c.PendingDocuments)
            .AsQueryable();

        if (User.IsCustomer())
        {
            query = query.Where(c => c.CustomerId == User.GetCustomerId());
        }
        else if (User.IsAdjuster())
        {
            query = query.Where(c => c.AssignedEmployeeId == User.GetEmployeeId());
        }
        else if (!User.IsAdmin())
        {
            return Ok(Array.Empty<Claim>());
        }

        var claims = await query.ToListAsync();
        return User.IsCustomer() ? Ok(claims.Select(CustomerClaimDto.From)) : Ok(claims);
    }

    [HttpGet("{id}")]
    public async Task<IActionResult> GetClaim(int id)
    {
        var claim = await _context.Claims
            .AsNoTracking()
            .Include(c => c.Customer)
            .Include(c => c.Policy)
            .Include(c => c.Auto!.Vehicle)
            .Include(c => c.Property!.InsuredProperty)
            .Include(c => c.ThirdPartyClaimant)
            .Include(c => c.Policy).ThenInclude(p => p.InsuredBusiness)
            .Include(c => c.AssignedEmployee)
            .Include(c => c.ClaimCoverages).ThenInclude(cc => cc.PolicyCoverage)
            .Include(c => c.PendingDocuments).ThenInclude(p => p.WaivedByEmployee)
            .FirstOrDefaultAsync(c => c.Id == id);

        if (claim is null)
        {
            return NotFound();
        }

        // Same scoping rules as GetClaims, applied to a single claim.
        var canAccess = User.IsAdmin()
            || (User.IsCustomer() && claim.CustomerId == User.GetCustomerId())
            || (User.IsAdjuster() && claim.AssignedEmployeeId == User.GetEmployeeId());

        if (!canAccess)
        {
            return StatusCode(StatusCodes.Status403Forbidden, "You do not have access to this claim.");
        }

        return User.IsCustomer() ? Ok(CustomerClaimDto.From(claim)) : Ok(claim);
    }

    // What the customer reported, mapped to coverage with Included / Not included. Contains
    // no internal data, so it shares GetClaim's access rules (owner, assigned adjuster, admin).
    [HttpGet("{id}/coverage-components")]
    public async Task<IActionResult> GetCoverageComponents(int id)
    {
        var claim = await _context.Claims.AsNoTracking().FirstOrDefaultAsync(c => c.Id == id);
        if (claim is null)
        {
            return NotFound();
        }

        var canAccess = User.IsAdmin()
            || (User.IsCustomer() && claim.CustomerId == User.GetCustomerId())
            || (User.IsAdjuster() && claim.AssignedEmployeeId == User.GetEmployeeId());
        if (!canAccess)
        {
            return StatusCode(StatusCodes.Status403Forbidden, "You do not have access to this claim.");
        }

        var policyCoverages = await _context.PolicyCoverages
            .AsNoTracking()
            .Where(c => c.PolicyId == claim.PolicyId)
            .ToListAsync();

        return Ok(CoverageComponents.ForClaim(claim, policyCoverages));
    }

    // Internal claim timeline (actor, action, state change, reason) — adjuster/admin only.
    [HttpGet("{id}/activity")]
    [Authorize(Roles = "Adjuster,Admin")]
    public async Task<IActionResult> GetClaimActivity(int id)
    {
        var claim = await _context.Claims.AsNoTracking().FirstOrDefaultAsync(c => c.Id == id);
        if (claim is null)
        {
            return NotFound();
        }

        if (!CanReview(claim))
        {
            return StatusCode(StatusCodes.Status403Forbidden, "You do not have access to this claim.");
        }

        var activity = await _context.ActivityLogs
            .AsNoTracking()
            .Where(a => a.ClaimId == id)
            .OrderByDescending(a => a.OccurredAt)
            .ThenByDescending(a => a.Id)
            .ToListAsync();

        return Ok(activity);
    }

    // Deterministic policy/coverage re-verification for the adjuster review stage.
    [HttpGet("{id}/verification")]
    [Authorize(Roles = "Adjuster,Admin")]
    public async Task<IActionResult> GetVerification(int id)
    {
        var claim = await _context.Claims.AsNoTracking().FirstOrDefaultAsync(c => c.Id == id);
        if (claim is null)
        {
            return NotFound();
        }

        if (!CanReview(claim))
        {
            return StatusCode(StatusCodes.Status403Forbidden, "You do not have access to this claim.");
        }

        return Ok(await _verificationService.VerifyAsync(claim));
    }

    [HttpPost("{id}/complete-verification")]
    [Authorize(Roles = "Adjuster")]
    public async Task<IActionResult> CompleteVerification(int id)
    {
        var claim = await _context.Claims.FindAsync(id);
        if (claim is null)
        {
            return NotFound();
        }

        if (!IsAssignedToCurrentAdjuster(claim))
        {
            return NotAssignedResult();
        }

        var verification = await _verificationService.VerifyAsync(claim);
        if (!verification.CanComplete)
        {
            return BadRequest(string.Join(" ", verification.BlockingReasons));
        }

        claim.VerificationCompletedAt = DateTime.UtcNow;
        _activityLogger.Log(ActivityAction.CoverageChecked, claim.Id, nameof(Claim), claim.Id, reason: "Verification completed");
        await _context.SaveChangesAsync();

        return Ok(claim);
    }

    [HttpGet("{id}/evaluation")]
    [Authorize(Roles = "Adjuster,Admin")]
    public async Task<IActionResult> GetEvaluation(int id)
    {
        var claim = await _context.Claims.AsNoTracking().FirstOrDefaultAsync(c => c.Id == id);
        if (claim is null)
        {
            return NotFound();
        }

        if (!CanReview(claim))
        {
            return StatusCode(StatusCodes.Status403Forbidden, "You do not have access to this claim.");
        }

        return Ok(await _evaluationService.GetAsync(claim));
    }

    [HttpPost("{id}/evaluation/finalize")]
    [Authorize(Roles = "Adjuster")]
    public Task<IActionResult> FinalizeEvaluation(int id, FinalizeEvaluationRequest request) =>
        EditEvaluationAsync(id, claim => _evaluationService.FinalizeAsync(claim, request, User.GetEmployeeId()!.Value));

    [HttpPost("{id}/evaluation/mark-stale")]
    [Authorize(Roles = "Adjuster")]
    public Task<IActionResult> MarkEvaluationStale(int id, MarkEvaluationStaleRequest request) =>
        EditEvaluationAsync(id, claim => _evaluationService.MarkStaleAsync(claim, request));

    [HttpPost("{id}/evaluation/revise")]
    [Authorize(Roles = "Adjuster")]
    public Task<IActionResult> ReviseEvaluation(int id) =>
        EditEvaluationAsync(id, claim => _evaluationService.ReviseAsync(claim, User.GetEmployeeId()!.Value));

    // Any version of this claim's evaluation, with its lines (history is never deleted).
    [HttpGet("{id}/evaluation/versions/{evaluationId}")]
    [Authorize(Roles = "Adjuster,Admin")]
    public async Task<IActionResult> GetEvaluationVersion(int id, int evaluationId)
    {
        var claim = await _context.Claims.AsNoTracking().FirstOrDefaultAsync(c => c.Id == id);
        if (claim is null)
        {
            return NotFound();
        }

        if (!CanReview(claim))
        {
            return StatusCode(StatusCodes.Status403Forbidden, "You do not have access to this claim.");
        }

        var version = await _evaluationService.GetVersionAsync(claim, evaluationId);
        return version is null ? NotFound() : Ok(version);
    }

    [HttpPost("{id}/evaluation/lines")]
    [Authorize(Roles = "Adjuster")]
    public Task<IActionResult> AddEvaluationLine(int id, EvaluationLineRequest request) =>
        EditEvaluationAsync(id, claim => _evaluationService.AddLineAsync(claim, request, User.GetEmployeeId()!.Value));

    // One click: every Needs review line with a company benchmark becomes Supported at its suggestion.
    [HttpPost("{id}/evaluation/lines/accept-suggested")]
    [Authorize(Roles = "Adjuster")]
    public Task<IActionResult> AcceptSuggestedLines(int id) =>
        EditEvaluationAsync(id, claim => _evaluationService.AcceptSuggestedAsync(claim));

    [HttpPut("{id}/evaluation/lines/{lineId}")]
    [Authorize(Roles = "Adjuster")]
    public Task<IActionResult> UpdateEvaluationLine(int id, int lineId, EvaluationLineRequest request) =>
        EditEvaluationAsync(id, claim => _evaluationService.UpdateLineAsync(claim, lineId, request));

    [HttpDelete("{id}/evaluation/lines/{lineId}")]
    [Authorize(Roles = "Adjuster")]
    public Task<IActionResult> DeleteEvaluationLine(int id, int lineId) =>
        EditEvaluationAsync(id, claim => _evaluationService.DeleteLineAsync(claim, lineId));

    // Shared by the evaluation line endpoints: only the assigned adjuster may change it.
    private async Task<IActionResult> EditEvaluationAsync(int id, Func<Claim, Task<EvaluationSaveResult>> edit)
    {
        var claim = await _context.Claims.FindAsync(id);
        if (claim is null)
        {
            return NotFound();
        }

        if (!IsAssignedToCurrentAdjuster(claim))
        {
            return NotAssignedResult();
        }

        var result = await edit(claim);
        if (result.IsNotFound)
        {
            return NotFound(result.ErrorMessage);
        }
        if (!result.Success)
        {
            return BadRequest(result.ErrorMessage);
        }

        return Ok(result.Evaluation);
    }

    [HttpPost]
    [Authorize(Roles = "Customer")]
    public async Task<IActionResult> CreateClaim(CreateClaimRequest request)
    {
        if (User.GetCustomerId() is null)
        {
            return BadRequest("An acting customer is required to submit a claim.");
        }

        // The smart-intake fields are set only by the server (ClaimDraftsController.SubmitIntake);
        // the form's JSON can't supply them, e.g. a made-up "verified from documents" snapshot.
        var formRequest = request with
        {
            RepairEstimatePending = false, PhotosPending = false, CostRange = null, DamagedArea = null, IntakeJson = null, SubmissionNote = null,
        };
        var result = await _claimCreationService.CreateClaimAsync(formRequest, User.GetCustomerId()!.Value);
        if (!result.Success)
        {
            return BadRequest(result.ErrorMessage);
        }

        // This path has no automatic approval step, so the claim gets its adjuster straight away.
        await _assignmentService.AssignNewClaimAsync(result.Claim!.Id, _activityLogger);
        return Created($"api/claims/{result.Claim!.Id}", await CustomerClaimDtoLoader.LoadAsync(_context, result.Claim.Id));
    }

    [HttpPost("{id}/start-review")]
    [Authorize(Roles = "Adjuster")]
    public async Task<IActionResult> StartReview(int id)
    {
        var claim = await _context.Claims.FindAsync(id);
        if (claim is null)
        {
            return NotFound();
        }

        if (!IsAssignedToCurrentAdjuster(claim))
        {
            return NotAssignedResult();
        }

        if (claim.Status != ClaimStatus.New)
        {
            return BadRequest($"Cannot start review: claim is in {claim.Status} status, expected New.");
        }

        claim.Status = ClaimStatus.UnderReview;
        LogStatusChange(ActivityAction.ClaimStatusChanged, claim, ClaimStatus.New, "Review started");
        await _context.SaveChangesAsync();

        return Ok(claim);
    }

    [HttpPost("{id}/approve")]
    [Authorize(Roles = "Adjuster")]
    public async Task<IActionResult> Approve(int id, ApproveClaimRequest request)
    {
        var claim = await _context.Claims.FindAsync(id);
        if (claim is null)
        {
            return NotFound();
        }

        if (!IsAssignedToCurrentAdjuster(claim))
        {
            return NotAssignedResult();
        }

        if (claim.Status != ClaimStatus.UnderReview)
        {
            return BadRequest($"Cannot approve: claim is in {claim.Status} status, expected UnderReview.");
        }

        // A document the customer promised must arrive first, or be waived with a reason.
        var outstanding = await PendingDocumentTracker.OutstandingAsync(_context, claim.Id);
        if (outstanding.Count > 0)
        {
            var first = outstanding[0];
            return BadRequest($"Waiting for the {DocumentWords(first.DocumentType)} (due {first.DueAt:d MMM yyyy}). " +
                "Approve once it arrives, or record why it isn't needed.");
        }

        // B2b: an open investigation blocks approval (denial stays possible), and approving a
        // High-risk claim needs a note on why the risk doesn't change the decision.
        if (claim.UnderInvestigation)
        {
            return BadRequest("Approval is blocked while the claim is under investigation. Close the investigation first; denial stays possible.");
        }
        var riskNote = request.RiskNote?.Trim();
        if (claim.RiskLevel == RiskLevel.High && (riskNote is null || riskNote.Length < 10))
        {
            return BadRequest("This claim is High risk: write why you approve it despite the risk (at least 10 characters).");
        }

        var gateError = await CheckDecisionGateAsync(claim, request.CustomerExplanation, request.InternalNote);
        if (gateError is not null)
        {
            return BadRequest(gateError);
        }

        // Only a finalized, current evaluation can support an approval (Evaluation design §20).
        if (claim.VerificationCompletedAt is null || !await _evaluationService.IsFinalizedAndCurrentAsync(claim))
        {
            return BadRequest("Complete verification and finalize the evaluation before approving.");
        }

        // Payable is the server-computed evaluation total; an approval must pay something.
        // (A covered loss fully absorbed by the deductible is deferred — not decided here.)
        if (claim.PayableAmount is not > 0m)
        {
            return BadRequest("The calculated payable is $0, so this claim cannot be approved. Handling of losses below the deductible is not supported yet.");
        }

        var evaluation = await _evaluationService.GetAsync(claim);
        if (request.DecisionType != evaluation.DerivedDecisionType)
        {
            return BadRequest(evaluation.DerivedDecisionType == DecisionType.Partial
                ? "This is a Partial Approval: some claimed damage was not supported in the evaluation."
                : "This is a Full Approval: all evaluated damage was supported.");
        }

        claim.Status = ClaimStatus.Approved;
        claim.DecisionType = request.DecisionType;
        RecordDecision(claim, request.CustomerExplanation!, request.InternalNote!,
            $"{request.DecisionType} approval, payable {claim.PayableAmount:0.00}");
        if (claim.RiskLevel == RiskLevel.High)
        {
            _activityLogger.Log(ActivityAction.ApprovedDespiteHighRisk, claim.Id, nameof(Claim), claim.Id,
                newState: $"Approved despite High risk ({claim.RiskScore} points)", reason: riskNote!.Length > 500 ? riskNote[..500] : riskNote);
        }
        await _context.SaveChangesAsync();
        // The decision freed one of this adjuster's open slots.
        await _assignmentService.RetryUnassignedAsync(_activityLogger);
        if (Notifier is { } approvedNotifier) await approvedNotifier.ApprovedAsync(claim.Id, automatically: false);

        return Ok(claim);
    }

    // The adjuster goes ahead without a document the customer promised (e.g. a police report for
    // minor single-car damage). The reason is internal and logged; the customer only sees that
    // the document is no longer needed.
    [HttpPost("{id}/pending-documents/{pendingId}/waive")]
    [Authorize(Roles = "Adjuster")]
    public async Task<IActionResult> WaivePendingDocument(int id, int pendingId, WaivePendingDocumentRequest request)
    {
        var claim = await _context.Claims.FindAsync(id);
        if (claim is null)
        {
            return NotFound();
        }

        if (!IsAssignedToCurrentAdjuster(claim))
        {
            return NotAssignedResult();
        }

        if (claim.Status is not (ClaimStatus.New or ClaimStatus.UnderReview or ClaimStatus.MoreInfoRequired))
        {
            return BadRequest($"Promised documents can't be waived on a claim in {claim.Status} status.");
        }

        var pending = await _context.ClaimPendingDocuments.FirstOrDefaultAsync(p => p.Id == pendingId && p.ClaimId == id);
        if (pending is null)
        {
            return NotFound();
        }

        if (!pending.IsOutstanding)
        {
            return BadRequest("This document has already been received or waived.");
        }

        var reason = request.Reason?.Trim();
        if (string.IsNullOrEmpty(reason) || reason.Length < 10)
        {
            return BadRequest("Explain why this document isn't needed (at least 10 characters).");
        }

        pending.WaivedAt = DateTime.UtcNow;
        pending.WaivedReason = reason.Length > 500 ? reason[..500] : reason;
        pending.WaivedByEmployeeId = User.GetEmployeeId();
        _activityLogger.Log(ActivityAction.PromisedDocumentWaived, claim.Id, nameof(ClaimPendingDocument), pending.Id,
            previousState: "Pending", newState: $"{DocumentWords(pending.DocumentType)} not needed", reason: pending.WaivedReason);
        await _context.SaveChangesAsync();

        return Ok(pending);
    }

    private static string DocumentWords(ClaimDocumentType type) => type switch
    {
        ClaimDocumentType.PoliceReport => "police report",
        ClaimDocumentType.RepairEstimate => "repair estimate",
        ClaimDocumentType.DamagePhoto => "damage photos",
        ClaimDocumentType.FireReport => "fire department report",
        ClaimDocumentType.RepairInvoice => "final repair invoice",
        _ => "document",
    };

    [HttpPost("{id}/deny")]
    [Authorize(Roles = "Adjuster")]
    public async Task<IActionResult> Deny(int id, DenyClaimRequest request)
    {
        var claim = await _context.Claims.FindAsync(id);
        if (claim is null)
        {
            return NotFound();
        }

        if (!IsAssignedToCurrentAdjuster(claim))
        {
            return NotAssignedResult();
        }

        if (claim.Status != ClaimStatus.UnderReview)
        {
            return BadRequest($"Cannot deny: claim is in {claim.Status} status, expected UnderReview.");
        }

        // Denial doesn't require an evaluation — it can follow from failed policy/coverage checks.
        var gateError = await CheckDecisionGateAsync(claim, request.CustomerExplanation, request.InternalNote);
        if (gateError is not null)
        {
            return BadRequest(gateError);
        }

        claim.Status = ClaimStatus.Denied;
        claim.DecisionType = null;
        RecordDecision(claim, request.CustomerExplanation!, request.InternalNote!, "Denied");
        await ClaimLedger.ReleaseReserveAsync(_context, claim, ClaimLedger.Today, User.GetEmployeeId(), "Claim denied");
        await _context.SaveChangesAsync();
        await _assignmentService.RetryUnassignedAsync(_activityLogger);
        if (Notifier is { } deniedNotifier) await deniedNotifier.DeniedAsync(claim.Id);

        return Ok(claim);
    }

    [HttpPost("{id}/request-more-info")]
    [Authorize(Roles = "Adjuster")]
    public async Task<IActionResult> RequestMoreInfo(int id, RequestMoreInfoRequest request)
    {
        if (User.GetEmployeeId() is null)
        {
            return BadRequest("An acting employee is required to request more information.");
        }

        var employeeId = User.GetEmployeeId()!.Value;

        var claim = await _context.Claims.FindAsync(id);
        if (claim is null)
        {
            return NotFound();
        }

        if (!IsAssignedToCurrentAdjuster(claim))
        {
            return NotAssignedResult();
        }

        if (claim.Status != ClaimStatus.UnderReview)
        {
            return BadRequest($"Cannot request more information: claim is in {claim.Status} status, expected UnderReview.");
        }

        if (string.IsNullOrWhiteSpace(request.Message))
        {
            return BadRequest("Message is required.");
        }

        var employeeExists = await _context.Employees.AnyAsync(e => e.Id == employeeId);
        if (!employeeExists)
        {
            return BadRequest($"Employee {employeeId} does not exist.");
        }

        claim.Status = ClaimStatus.MoreInfoRequired;

        _context.InformationRequests.Add(new InformationRequest
        {
            ClaimId = claim.Id,
            RequestedByEmployeeId = employeeId,
            Message = request.Message,
            RequestedDocumentTypes = RequestedDocumentTypesHelper.Format(request.RequestedDocumentTypes),
            Status = InformationRequestStatus.Open,
            EvidenceFindingKey = request.EvidenceFindingKey is { Length: > 0 and <= 100 } key ? key : null,
        });
        LogStatusChange(ActivityAction.InformationRequested, claim, ClaimStatus.UnderReview, request.Message);

        await _context.SaveChangesAsync();
        if (Notifier is { } requestNotifier)
            await requestNotifier.InformationRequestedAsync(claim.Id, request.Message!, RequestedDocumentTypesHelper.Format(request.RequestedDocumentTypes));

        return Ok(claim);
    }

    [HttpPost("{id}/resume-review")]
    [Authorize(Roles = "Adjuster")]
    public async Task<IActionResult> ResumeReview(int id)
    {
        var claim = await _context.Claims.FindAsync(id);
        if (claim is null)
        {
            return NotFound();
        }

        if (!IsAssignedToCurrentAdjuster(claim))
        {
            return NotAssignedResult();
        }

        if (claim.Status != ClaimStatus.MoreInfoRequired)
        {
            return BadRequest($"Cannot resume review: claim is in {claim.Status} status, expected MoreInfoRequired.");
        }

        claim.Status = ClaimStatus.UnderReview;
        LogStatusChange(ActivityAction.ClaimStatusChanged, claim, ClaimStatus.MoreInfoRequired, "Review resumed");
        await _context.SaveChangesAsync();

        return Ok(claim);
    }

    [HttpPost("{id}/start-settlement")]
    [Authorize(Roles = "Adjuster")]
    public Task<IActionResult> StartSettlement(int id) =>
        SettlementActionAsync(id, claim => _settlementService.StartAsync(claim, User.GetEmployeeId()!.Value));

    // Records how the approved amount was settled (amount, method, reference, internal note).
    [HttpPost("{id}/settlement")]
    [Authorize(Roles = "Adjuster")]
    public Task<IActionResult> RecordSettlement(int id, RecordSettlementRequest request) =>
        SettlementActionAsync(id, claim => _settlementService.RecordAsync(claim, request, User.GetEmployeeId()!.Value));

    // Home claims (LOB Phase 4c): the payment of the held-back amount after the final repair invoice.
    [HttpPost("{id}/settlement/second-payment")]
    [Authorize(Roles = "Adjuster")]
    public Task<IActionResult> RecordSecondPayment(int id, SecondPaymentRequest request) =>
        SettlementActionAsync(id, claim => _settlementService.RecordSecondPaymentAsync(claim, request, User.GetEmployeeId()!.Value));

    // The most the second payment can be for these totals (shown while the adjuster types them).
    [HttpGet("{id}/settlement/second-payment-suggestion")]
    [Authorize(Roles = "Adjuster")]
    public async Task<IActionResult> SuggestSecondPayment(int id, [FromQuery] decimal? invoiceTotal, [FromQuery] decimal? receiptsTotal)
    {
        var claim = await _context.Claims.FindAsync(id);
        if (claim is null) return NotFound();
        if (!IsAssignedToCurrentAdjuster(claim)) return NotAssignedResult();
        return Ok(new { suggested = await _settlementService.SuggestedSecondPaymentAsync(claim, invoiceTotal, receiptsTotal) });
    }

    // Home claims: no proof of repair by the due date; the held-back amount isn't paid and the claim closes.
    [HttpPost("{id}/settlement/close-without-held-back")]
    [Authorize(Roles = "Adjuster")]
    public async Task<IActionResult> CloseWithoutHeldBack(int id, CloseWithoutHeldBackRequest request)
    {
        var result = await SettlementActionAsync(id, claim => _settlementService.CloseWithoutHeldBackAsync(claim, request.Reason, User.GetEmployeeId()!.Value));
        if (result is OkObjectResult && Notifier is { } closedNotifier) await closedNotifier.ClosedAsync(id);
        return result;
    }

    // Closes a settled claim, or a denied one (Denied -> Closed keeps the denial reason).
    [HttpPost("{id}/close")]
    [Authorize(Roles = "Adjuster")]
    public async Task<IActionResult> CloseClaim(int id)
    {
        var result = await SettlementActionAsync(id, claim => _settlementService.CloseAsync(claim));
        if (result is OkObjectResult && Notifier is { } closedNotifier) await closedNotifier.ClosedAsync(id);
        return result;
    }

    // Stage 5: the claim's facts, money record (per pot and each dated row) and status history, for the
    // admin or the assigned adjuster. What a loss run adds up; never for customers.
    [HttpGet("{id}/record")]
    public async Task<IActionResult> GetRecord(int id)
    {
        var claim = await _context.Claims.AsNoTracking().FirstOrDefaultAsync(c => c.Id == id);
        if (claim is null)
        {
            return NotFound();
        }
        if (!CanReview(claim))
        {
            return StatusCode(StatusCodes.Status403Forbidden, "You do not have access to this claim.");
        }
        return Ok(await new ClaimRecordService(_context).GetClaimAsync(id));
    }

    // The settlement record: full for the assigned adjuster/admin; amount, date and reference
    // only for the claim's customer. 404 until settlement has started.
    [HttpGet("{id}/settlement")]
    public async Task<IActionResult> GetSettlement(int id)
    {
        var claim = await _context.Claims.AsNoTracking().FirstOrDefaultAsync(c => c.Id == id);
        if (claim is null)
        {
            return NotFound();
        }

        var isOwner = User.IsCustomer() && claim.CustomerId == User.GetCustomerId();
        if (!isOwner && !CanReview(claim))
        {
            return StatusCode(StatusCodes.Status403Forbidden, "You do not have access to this claim.");
        }

        var settlement = await _settlementService.GetAsync(id);
        if (settlement is null)
        {
            return NotFound();
        }

        if (isOwner)
        {
            return Ok(CustomerSettlementDto.From(settlement));
        }

        var recordedBy = settlement.RecordedByEmployeeId is null
            ? null
            : await _context.Employees.Where(e => e.Id == settlement.RecordedByEmployeeId)
                .Select(e => e.FirstName + " " + e.LastName).FirstOrDefaultAsync();
        return Ok(SettlementDto.From(settlement, recordedBy));
    }

    private async Task<IActionResult> SettlementActionAsync(int id, Func<Claim, Task<string?>> action)
    {
        var claim = await _context.Claims.FindAsync(id);
        if (claim is null)
        {
            return NotFound();
        }

        if (!IsAssignedToCurrentAdjuster(claim))
        {
            return NotAssignedResult();
        }

        var error = await action(claim);
        return error is null ? Ok(claim) : BadRequest(error);
    }

    // Workflow actions are only allowed for the adjuster the claim is assigned to — the
    // Adjuster role alone is not enough, or any adjuster could act on any claim by id.
    private bool IsAssignedToCurrentAdjuster(Claim claim) =>
        User.GetEmployeeId() is not null && claim.AssignedEmployeeId == User.GetEmployeeId();

    // Checks shared by approve and deny.
    private async Task<string?> CheckDecisionGateAsync(Claim claim, string? customerExplanation, string? internalNote)
    {
        if (string.IsNullOrWhiteSpace(customerExplanation))
        {
            return "A customer-facing explanation is required.";
        }

        if (string.IsNullOrWhiteSpace(internalNote))
        {
            return "An internal adjuster note is required.";
        }

        var openRequests = await _context.InformationRequests
            .CountAsync(r => r.ClaimId == claim.Id && r.Status == InformationRequestStatus.Open);
        return openRequests > 0 ? $"{openRequests} information request(s) are still open." : null;
    }

    // The customer explanation is what the customer sees (DecisionReason); the internal note
    // becomes an adjuster/admin-only ClaimNote. Both persist with the decision's activity row
    // in the caller's single SaveChangesAsync.
    private void RecordDecision(Claim claim, string customerExplanation, string internalNote, string summary)
    {
        claim.DecisionReason = customerExplanation.Trim();
        _context.ClaimNotes.Add(new ClaimNote
        {
            ClaimId = claim.Id,
            EmployeeId = User.GetEmployeeId()!.Value,
            Text = $"Decision note: {internalNote.Trim()}",
        });
        LogStatusChange(ActivityAction.ClaimDecisionMade, claim, ClaimStatus.UnderReview, summary);
    }

    // Read access to internal review data (activity, verification): admin, or the assigned adjuster.
    private bool CanReview(Claim claim) =>
        User.IsAdmin() || (User.IsAdjuster() && IsAssignedToCurrentAdjuster(claim));

    private ObjectResult NotAssignedResult() =>
        StatusCode(StatusCodes.Status403Forbidden, "You are not assigned to this claim.");

    // Staged on the same DbContext, so it is persisted by the action's own SaveChangesAsync
    // together with the status change it describes.
    private void LogStatusChange(ActivityAction action, Claim claim, ClaimStatus previousStatus, string? reason = null) =>
        _activityLogger.Log(action, claim.Id, nameof(Claim), claim.Id, previousStatus.ToString(), claim.Status.ToString(), reason);
}

public record CreateClaimRequest(
    int PolicyId,
    IncidentType IncidentType,
    string IncidentTypeLabel,
    string IncidentDescription,
    DateOnly IncidentDate,
    TimeOnly IncidentTime,
    string IncidentLocation,
    decimal? EstimatedLossAmount,
    PoliceReportStatus PoliceReportStatus,
    bool OwnVehicleDamaged = false,
    bool OtherPropertyDamaged = false,
    bool OtherPersonInjured = false,
    bool NeededTowingOrRental = false,
    int? VehicleId = null,
    // Smart intake only: set by the server, stripped from the form's own request.
    bool RepairEstimatePending = false,
    bool PhotosPending = false,
    string? CostRange = null,
    string? DamagedArea = null,
    string? IntakeJson = null,
    string? SubmissionNote = null,
    // Homeowners (LOB Phase 4b): what was damaged at the home and what happened after.
    bool HouseDamaged = false,
    bool OtherStructuresDamaged = false,
    bool BelongingsDamaged = false,
    bool StayedElsewhere = false,
    DateOnly? StayedElsewhereSince = null,
    bool? SafeToLiveIn = null,
    bool FireDepartmentCalled = false,
    string? FireReportNumber = null,
    bool FireReportPending = false);

public record RequestMoreInfoRequest(
    string Message,
    List<ClaimDocumentType>? RequestedDocumentTypes,
    string? EvidenceFindingKey = null);   // asked about a finding of the evidence check

public record ApproveClaimRequest(DecisionType DecisionType, string? CustomerExplanation, string? InternalNote, string? RiskNote = null);

public record DenyClaimRequest(string? CustomerExplanation, string? InternalNote);

public record WaivePendingDocumentRequest(string? Reason);
