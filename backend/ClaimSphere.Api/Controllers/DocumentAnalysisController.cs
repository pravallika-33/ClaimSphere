using ClaimSphere.Api.Data;
using ClaimSphere.Api.Helpers;
using ClaimSphere.Api.Models;
using ClaimSphere.Api.Services.Ai;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ClaimSphere.Api.Controllers;

// AI repair estimate analysis. Only the assigned adjuster analyzes and reviews; an admin may read.
// Customers never reach these endpoints, and nothing here changes coverage, amounts or status.
[ApiController]
[Authorize(Roles = "Adjuster,Admin")]
public class DocumentAnalysisController : ControllerBase
{
    private readonly ApplicationDbContext _context;
    private readonly DocumentAnalysisService _analyses;
    private readonly DocumentReviewService _reviews;

    public DocumentAnalysisController(ApplicationDbContext context, DocumentAnalysisService analyses, DocumentReviewService reviews)
    {
        _context = context;
        _analyses = analyses;
        _reviews = reviews;
    }

    // Runs the ClaimSphere review or the AI review of one document (A2b), then returns the
    // claim's document reviews. A failed run keeps the earlier reviews and says why.
    [HttpPost("api/claimdocuments/{id}/reviews")]
    public async Task<IActionResult> RunReview(int id, [FromQuery] DocumentReviewKind kind, [FromQuery] string? provider, CancellationToken cancellationToken)
    {
        var document = await _context.ClaimDocuments.Include(d => d.Claim).FirstOrDefaultAsync(d => d.Id == id, cancellationToken);
        if (document is null)
        {
            return NotFound();
        }
        if (!IsAssigned(document.Claim))
        {
            return NotAssigned();
        }
        if (!Enum.IsDefined(kind))
        {
            return BadRequest("Unknown review kind.");
        }

        var failure = await _reviews.RunAsync(document, kind, provider, User.GetEmployeeId()!.Value, cancellationToken);
        return failure is null ? Ok(await _reviews.GetForClaimAsync(document.Claim)) : BadRequest(failure);
    }

    // The latest ClaimSphere review and AI review of each document on a claim (Verification tab).
    [HttpGet("api/claims/{id}/document-reviews")]
    public async Task<IActionResult> GetReviews(int id)
    {
        var claim = await _context.Claims.AsNoTracking().FirstOrDefaultAsync(c => c.Id == id);
        if (claim is null)
        {
            return NotFound();
        }
        if (!CanRead(claim))
        {
            return StatusCode(StatusCodes.Status403Forbidden, "You do not have access to this claim.");
        }

        return Ok(await _reviews.GetForClaimAsync(claim));
    }

    [HttpPost("api/claimdocuments/{id}/analysis")]
    public async Task<IActionResult> Analyze(int id, [FromQuery] string? provider, [FromQuery] bool reanalyze, CancellationToken cancellationToken)
    {
        var document = await _context.ClaimDocuments.Include(d => d.Claim).FirstOrDefaultAsync(d => d.Id == id, cancellationToken);
        if (document is null)
        {
            return NotFound();
        }
        if (!IsAssigned(document.Claim))
        {
            return NotAssigned();
        }

        return ToResult(await _analyses.AnalyzeAsync(document, provider, reanalyze, User.GetEmployeeId()!.Value, cancellationToken));
    }

    [HttpGet("api/claimdocuments/{id}/analysis")]
    public async Task<IActionResult> GetForDocument(int id)
    {
        var document = await _context.ClaimDocuments.AsNoTracking().Include(d => d.Claim).FirstOrDefaultAsync(d => d.Id == id);
        if (document is null)
        {
            return NotFound();
        }
        if (!CanRead(document.Claim))
        {
            return StatusCode(StatusCodes.Status403Forbidden, "You do not have access to this claim.");
        }

        return Ok(await _analyses.GetForDocumentAsync(document));
    }

    // The latest analysis of each repair estimate on a claim (the Evaluation tab's lines panel).
    [HttpGet("api/claims/{id}/document-analyses")]
    public async Task<IActionResult> GetForClaim(int id)
    {
        var claim = await _context.Claims.AsNoTracking().FirstOrDefaultAsync(c => c.Id == id);
        if (claim is null)
        {
            return NotFound();
        }
        if (!CanRead(claim))
        {
            return StatusCode(StatusCodes.Status403Forbidden, "You do not have access to this claim.");
        }

        return Ok(await _analyses.GetLatestForClaimAsync(claim));
    }

    [HttpPost("api/documentanalyses/{id}/review")]
    public async Task<IActionResult> Review(int id, ReviewAnalysisRequest request)
    {
        var analysis = await LoadAsync(id);
        if (analysis is null)
        {
            return NotFound();
        }
        if (!IsAssigned(analysis.Claim))
        {
            return NotAssigned();
        }

        return ToResult(await _analyses.ReviewAsync(analysis, request.Outcome, request.Note, User.GetEmployeeId()!.Value));
    }

    [HttpPost("api/documentanalyses/{id}/apply-to-evaluation")]
    public async Task<IActionResult> ApplyToEvaluation(int id, ApplyAnalysisRequest? request)
    {
        var analysis = await LoadAsync(id);
        if (analysis is null)
        {
            return NotFound();
        }
        if (!IsAssigned(analysis.Claim))
        {
            return NotAssigned();
        }

        var result = await _analyses.ApplyToEvaluationAsync(analysis, request?.ClaimCoverageId, User.GetEmployeeId()!.Value);
        return result.Success ? Ok(result.Evaluation) : BadRequest(result.ErrorMessage);
    }

    private Task<DocumentAnalysis?> LoadAsync(int id) =>
        _context.DocumentAnalyses.Include(a => a.Claim).Include(a => a.ClaimDocument).FirstOrDefaultAsync(a => a.Id == id);

    private IActionResult ToResult(DocumentAnalysisResult result) =>
        result.Success ? Ok(result.Analysis) : BadRequest(result.ErrorMessage);

    // Changes: only the adjuster the claim is assigned to (not admins, not other adjusters).
    private bool IsAssigned(Claim claim) =>
        User.IsAdjuster() && User.GetEmployeeId() is not null && claim.AssignedEmployeeId == User.GetEmployeeId();

    private bool CanRead(Claim claim) => User.IsAdmin() || IsAssigned(claim);

    private ObjectResult NotAssigned() => StatusCode(StatusCodes.Status403Forbidden, "You are not assigned to this claim.");
}
