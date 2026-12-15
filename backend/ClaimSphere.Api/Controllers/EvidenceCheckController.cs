using ClaimSphere.Api.Data;
using ClaimSphere.Api.Helpers;
using ClaimSphere.Api.Models;
using ClaimSphere.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ClaimSphere.Api.Controllers;

// The evidence check of a claim (B1): does the story agree with the documents? Only the assigned
// adjuster reads it and explains findings; an admin may read. Customers never reach it, and
// nothing here changes the claim.
[ApiController]
[Authorize(Roles = "Adjuster,Admin")]
[Route("api/claims/{id}/evidence-check")]
public class EvidenceCheckController : ControllerBase
{
    private readonly ApplicationDbContext _context;
    private readonly EvidenceCheckService _evidence;
    private readonly RiskSignalService _risk;
    private readonly DocumentAutoReview _autoReview;
    private readonly RiskLevelService _riskLevel;

    public EvidenceCheckController(ApplicationDbContext context, EvidenceCheckService evidence, RiskSignalService risk, DocumentAutoReview autoReview,
        RiskLevelService riskLevel)
    {
        _riskLevel = riskLevel;
        _context = context;
        _evidence = evidence;
        _risk = risk;
        _autoReview = autoReview;
    }

    // The claim's risk level with its reasons and investigations (B2b), worked out again now.
    [HttpGet("~/api/claims/{id}/risk")]
    public async Task<IActionResult> GetRisk(int id, CancellationToken cancellationToken)
    {
        var claim = await _context.Claims.AsNoTracking().FirstOrDefaultAsync(c => c.Id == id, cancellationToken);
        if (claim is null)
        {
            return NotFound();
        }
        if (!User.IsAdmin() && !IsAssigned(claim))
        {
            return StatusCode(StatusCodes.Status403Forbidden, "You do not have access to this claim.");
        }

        return Ok(await _riskLevel.UpdateAsync(id, cancellationToken));
    }

    [HttpPost("~/api/claims/{id}/investigation")]
    [Authorize(Roles = "Adjuster")]
    public async Task<IActionResult> OpenInvestigation(int id, OpenInvestigationRequest request)
    {
        var (claim, refusal) = await AssignedClaimAsync(id);
        if (claim is null)
        {
            return refusal!;
        }
        var failure = await _riskLevel.OpenInvestigationAsync(id, request.Reason, User.GetEmployeeId()!.Value);
        return failure is null ? Ok(await _riskLevel.UpdateAsync(id)) : BadRequest(failure);
    }

    [HttpPost("~/api/claims/{id}/investigation/close")]
    [Authorize(Roles = "Adjuster")]
    public async Task<IActionResult> CloseInvestigation(int id, CloseInvestigationRequest request)
    {
        var (claim, refusal) = await AssignedClaimAsync(id);
        if (claim is null)
        {
            return refusal!;
        }
        var failure = await _riskLevel.CloseInvestigationAsync(id, request.Outcome, request.Findings, User.GetEmployeeId()!.Value);
        if (failure is not null)
        {
            return BadRequest(failure);
        }
        // A new labelled example: the fraud model learns from it (when there are enough).
        if (HttpContext?.RequestServices?.GetService<Services.Fraud.FraudModel>() is { } model)
        {
            try
            {
                await model.TrainAsync();
            }
            catch (Exception ex)
            {
                HttpContext.RequestServices.GetService<ILogger<EvidenceCheckController>>()?.LogWarning(ex, "Fraud model retraining failed");
            }
        }
        return Ok(await _riskLevel.UpdateAsync(id));
    }

    // Each document's two readings side by side, and whether it was reviewed automatically or
    // needs the adjuster (B1c). Reviews what can be reviewed automatically on the way.
    [HttpGet("~/api/claims/{id}/document-states")]
    public async Task<IActionResult> GetDocumentStates(int id, CancellationToken cancellationToken)
    {
        var claim = await _context.Claims.AsNoTracking().FirstOrDefaultAsync(c => c.Id == id, cancellationToken);
        if (claim is null)
        {
            return NotFound();
        }
        if (!User.IsAdmin() && !IsAssigned(claim))
        {
            return StatusCode(StatusCodes.Status403Forbidden, "You do not have access to this claim.");
        }

        return Ok(await _autoReview.RunAsync(id, cancellationToken));
    }

    // The claim's risk signals (B2): explainable reasons to look closer, across all claims.
    [HttpGet("~/api/claims/{id}/risk-signals")]
    public async Task<IActionResult> GetRiskSignals(int id, CancellationToken cancellationToken)
    {
        var claim = await _context.Claims.AsNoTracking().FirstOrDefaultAsync(c => c.Id == id, cancellationToken);
        if (claim is null)
        {
            return NotFound();
        }
        if (!User.IsAdmin() && !IsAssigned(claim))
        {
            return StatusCode(StatusCodes.Status403Forbidden, "You do not have access to this claim.");
        }

        return Ok(await _risk.GetAsync(id, cancellationToken));
    }

    [HttpGet]
    public async Task<IActionResult> Get(int id)
    {
        var claim = await _context.Claims.AsNoTracking().FirstOrDefaultAsync(c => c.Id == id);
        if (claim is null)
        {
            return NotFound();
        }
        if (!User.IsAdmin() && !IsAssigned(claim))
        {
            return StatusCode(StatusCodes.Status403Forbidden, "You do not have access to this claim.");
        }

        return Ok(await _evidence.GetAsync(id));
    }

    // The adjuster closes a finding with an outcome and, where needed, a note (internal, logged).
    [HttpPost("{key}/resolve")]
    [Authorize(Roles = "Adjuster")]
    public async Task<IActionResult> Resolve(int id, string key, ResolveFindingRequest request)
    {
        var (claim, refusal) = await AssignedClaimAsync(id);
        if (claim is null)
        {
            return refusal!;
        }

        var failure = await _evidence.ResolveAsync(claim, key, request.Outcome, request.Note, User.GetEmployeeId()!.Value);
        return failure is null ? Ok(await _evidence.GetAsync(id)) : BadRequest(failure);
    }

    [HttpDelete("{key}/resolve")]
    [Authorize(Roles = "Adjuster")]
    public async Task<IActionResult> Reopen(int id, string key)
    {
        var (claim, refusal) = await AssignedClaimAsync(id);
        if (claim is null)
        {
            return refusal!;
        }

        var failure = await _evidence.ReopenAsync(claim, key);
        return failure is null ? Ok(await _evidence.GetAsync(id)) : BadRequest(failure);
    }

    // What correcting the incident type would change, and what backs each version.
    [HttpGet("~/api/claims/{id}/incident-type/preview")]
    [Authorize(Roles = "Adjuster")]
    public async Task<IActionResult> PreviewCorrection(int id, [FromQuery] IncidentType to)
    {
        var (claim, refusal) = await AssignedClaimAsync(id);
        if (claim is null)
        {
            return refusal!;
        }

        var (preview, error) = await _evidence.PreviewCorrectionAsync(claim, to);
        return preview is null ? BadRequest(error) : Ok(preview);
    }

    [HttpPost("~/api/claims/{id}/incident-type")]
    [Authorize(Roles = "Adjuster")]
    public async Task<IActionResult> CorrectIncidentType(int id, CorrectIncidentTypeRequest request)
    {
        var (claim, refusal) = await AssignedClaimAsync(id);
        if (claim is null)
        {
            return refusal!;
        }

        var failure = await _evidence.CorrectIncidentTypeAsync(claim, request.IncidentType, request.Reason, User.GetEmployeeId()!.Value);
        return failure is null ? Ok(await _evidence.GetAsync(id)) : BadRequest(failure);
    }

    private async Task<(Claim? Claim, IActionResult? Refusal)> AssignedClaimAsync(int id)
    {
        var claim = await _context.Claims.AsNoTracking().FirstOrDefaultAsync(c => c.Id == id);
        if (claim is null)
        {
            return (null, NotFound());
        }
        return IsAssigned(claim) ? (claim, null) : (null, NotAssigned());
    }

    private bool IsAssigned(Claim claim) =>
        User.IsAdjuster() && User.GetEmployeeId() is not null && claim.AssignedEmployeeId == User.GetEmployeeId();

    private ObjectResult NotAssigned() => StatusCode(StatusCodes.Status403Forbidden, "You are not assigned to this claim.");
}

public record ResolveFindingRequest(EvidenceOutcome Outcome, string? Note);

public record CorrectIncidentTypeRequest(IncidentType IncidentType, string? Reason);

public record OpenInvestigationRequest(string? Reason);

public record CloseInvestigationRequest(InvestigationOutcome Outcome, string? Findings);
