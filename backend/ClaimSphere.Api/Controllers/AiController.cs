using ClaimSphere.Api.Data;
using ClaimSphere.Api.Helpers;
using ClaimSphere.Api.Models;
using ClaimSphere.Api.Services.Ai;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ClaimSphere.Api.Controllers;

// Adjuster-facing AI assistance. Customers never reach these endpoints, and the AI only
// summarizes or reads; it never changes a claim.
[ApiController]
[Authorize(Roles = "Adjuster,Admin")]
public class AiController : ControllerBase
{
    private readonly ApplicationDbContext _context;
    private readonly AiProviderRegistry _providers;
    private readonly ClaimSummaryService _summaries;

    public AiController(ApplicationDbContext context, AiProviderRegistry providers, ClaimSummaryService summaries)
    {
        _context = context;
        _providers = providers;
        _summaries = summaries;
    }

    // The AIs the adjuster can choose from for a task: names and models only, never URLs or tokens.
    [HttpGet("api/ai/providers")]
    public IActionResult GetProviders([FromQuery] string task = AiTasks.ClaimSummary) =>
        AiTasks.IsKnown(task) ? Ok(_providers.Available(task)) : BadRequest($"Unknown AI task '{task}'.");

    [HttpGet("api/claims/{id}/ai-summary")]
    public async Task<IActionResult> GetSummary(int id)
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

        return Ok(await _summaries.GetAsync(claim));
    }

    // Generates (or refreshes) the summary with the chosen AI; the default AI when none is given.
    [HttpPost("api/claims/{id}/ai-summary")]
    public async Task<IActionResult> GenerateSummary(int id, [FromQuery] string? provider, CancellationToken cancellationToken)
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

        var result = await _summaries.GenerateAsync(claim, provider, User.GetEmployeeId(), cancellationToken);
        if (result.Success)
        {
            return Ok(result.Summary);
        }

        // A provider outage is not the adjuster's fault: 503 lets the screen show "Summary unavailable".
        return result.IsBadRequest
            ? BadRequest(result.ErrorMessage)
            : StatusCode(StatusCodes.Status503ServiceUnavailable, result.ErrorMessage);
    }

    // Same rule as the claim review data: an admin, or the adjuster assigned to the claim.
    private bool CanReview(Claim claim) =>
        User.IsAdmin() || (User.IsAdjuster() && User.GetEmployeeId() is not null && claim.AssignedEmployeeId == User.GetEmployeeId());
}
