using ClaimSphere.Api.Data;
using ClaimSphere.Api.Helpers;
using ClaimSphere.Api.Models;
using ClaimSphere.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ClaimSphere.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize]
public class InformationRequestsController : ControllerBase
{
    private readonly ApplicationDbContext _context;
    private readonly IActivityLogger _activityLogger;

    public InformationRequestsController(ApplicationDbContext context, IActivityLogger activityLogger)
    {
        _context = context;
        _activityLogger = activityLogger;
    }

    [HttpGet]
    public async Task<IActionResult> GetInformationRequests()
    {
        var query = _context.InformationRequests.AsNoTracking();

        if (User.IsCustomer())
        {
            query = query.Where(r => r.Claim.CustomerId == User.GetCustomerId());
        }
        else if (User.IsAdjuster())
        {
            query = query.Where(r => r.Claim.AssignedEmployeeId == User.GetEmployeeId());
        }
        else if (!User.IsAdmin())
        {
            return Ok(Array.Empty<InformationRequest>());
        }

        var informationRequests = await query.ToListAsync();

        // The customer only needs to know a withdrawn request is no longer needed — the
        // adjuster's reason and who withdrew it are internal.
        if (User.IsCustomer())
        {
            foreach (var request in informationRequests)
            {
                request.WithdrawalReason = null;
                request.WithdrawnByEmployeeId = null;
            }
        }

        return Ok(informationRequests);
    }

    // The assigned adjuster takes back an open request (no longer needed, or made by mistake).
    // Withdrawing the claim's last open request while it waits on the customer returns the
    // claim to Under review, since the customer no longer owes anything.
    [HttpPost("{id}/withdraw")]
    [Authorize(Roles = "Adjuster")]
    public async Task<IActionResult> Withdraw(int id, WithdrawInformationRequestRequest request)
    {
        var informationRequest = await _context.InformationRequests
            .Include(r => r.Claim)
            .FirstOrDefaultAsync(r => r.Id == id);
        if (informationRequest is null)
        {
            return NotFound();
        }

        var employeeId = User.GetEmployeeId();
        var claim = informationRequest.Claim;
        if (employeeId is null || claim.AssignedEmployeeId != employeeId)
        {
            return StatusCode(StatusCodes.Status403Forbidden, "You are not assigned to this claim.");
        }

        if (informationRequest.Status != InformationRequestStatus.Open)
        {
            return BadRequest($"Only an open request can be withdrawn; this one is {informationRequest.Status}.");
        }

        if (string.IsNullOrWhiteSpace(request.Reason))
        {
            return BadRequest("A reason is required to withdraw a request.");
        }

        var reason = request.Reason.Trim();
        informationRequest.Status = InformationRequestStatus.Withdrawn;
        informationRequest.WithdrawnAt = DateTime.UtcNow;
        informationRequest.WithdrawnByEmployeeId = employeeId;
        informationRequest.WithdrawalReason = reason;
        _activityLogger.Log(ActivityAction.InformationRequestWithdrawn, claim.Id, nameof(InformationRequest), informationRequest.Id,
            InformationRequestStatus.Open.ToString(), InformationRequestStatus.Withdrawn.ToString(), reason);

        var otherOpenRequests = await _context.InformationRequests
            .AnyAsync(r => r.ClaimId == claim.Id && r.Id != informationRequest.Id && r.Status == InformationRequestStatus.Open);
        if (claim.Status == ClaimStatus.MoreInfoRequired && !otherOpenRequests)
        {
            claim.Status = ClaimStatus.UnderReview;
            _activityLogger.Log(ActivityAction.ClaimStatusChanged, claim.Id, nameof(Claim), claim.Id,
                ClaimStatus.MoreInfoRequired.ToString(), ClaimStatus.UnderReview.ToString(), "Last open request withdrawn");
        }

        await _context.SaveChangesAsync();
        return Ok(informationRequest);
    }
}

public record WithdrawInformationRequestRequest(string? Reason);
