using ClaimSphere.Api.Services.ClaimRules;
using ClaimSphere.Api.Helpers;
using ClaimSphere.Api.Models;
using ClaimSphere.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ClaimSphere.Api.Controllers;

// Backs the Report-a-Claim wizard's progressive eligibility checks. Not wired into
// any frontend yet (that's a later step) — this is the backend service surface only.
[ApiController]
[Route("api/[controller]")]
[Authorize(Roles = "Customer")]
public class ClaimEligibilityController : ControllerBase
{
    private readonly ClaimEligibilityService _eligibilityService;

    public ClaimEligibilityController(ClaimEligibilityService eligibilityService)
    {
        _eligibilityService = eligibilityService;
    }

    [HttpPost("check-policy")]
    public async Task<IActionResult> CheckPolicy(CheckPolicyRequest request)
    {
        var customerId = User.GetCustomerId();
        if (customerId is null)
        {
            return BadRequest("An acting customer is required.");
        }

        var result = await _eligibilityService.CheckPolicySelectionAsync(customerId.Value, request.PolicyId, request.VehicleId);
        return Ok(result);
    }

    [HttpPost("check-incident-date")]
    public async Task<IActionResult> CheckIncidentDate(CheckIncidentDateRequest request)
    {
        var customerId = User.GetCustomerId();
        if (customerId is null)
        {
            return BadRequest("An acting customer is required.");
        }

        if (!await _eligibilityService.IsPolicyOwnedByCustomerAsync(request.PolicyId, customerId.Value))
        {
            return StatusCode(StatusCodes.Status403Forbidden, "You do not have access to this policy.");
        }

        var result = await _eligibilityService.CheckIncidentDateAsync(request.PolicyId, request.IncidentDate);
        return Ok(result);
    }

    // The wizard's single consolidated pre-submission checkpoint: ownership, policy and
    // vehicle validity, date, and the coverage components derived from the reported facts.
    [HttpPost("check-claim")]
    public async Task<IActionResult> CheckClaim(CheckClaimRequest request)
    {
        var customerId = User.GetCustomerId();
        if (customerId is null)
        {
            return BadRequest("An acting customer is required.");
        }

        // A home (fire or smoke, LOB Phase 4b) is checked on what was damaged instead of the car facts.
        if (request.IncidentType == IncidentType.Fire)
        {
            return Ok(await _eligibilityService.CheckHomeClaimEligibilityAsync(customerId.Value, request.PolicyId, request.IncidentDate,
                new HomeFacts(request.HouseDamaged, request.OtherStructuresDamaged, request.BelongingsDamaged, request.StayedElsewhere)));
        }

        var result = await _eligibilityService.CheckClaimEligibilityAsync(
            customerId.Value, request.PolicyId, request.VehicleId, request.IncidentDate, request.IncidentType,
            new IncidentFacts(request.OwnVehicleDamaged, request.OtherPropertyDamaged,
                request.OtherPersonInjured, request.NeededTowingOrRental));

        return Ok(result);
    }
}

public record CheckPolicyRequest(int PolicyId, int? VehicleId = null);

public record CheckIncidentDateRequest(int PolicyId, DateOnly IncidentDate);

public record CheckClaimRequest(
    int PolicyId,
    DateOnly IncidentDate,
    IncidentType IncidentType,
    bool OwnVehicleDamaged = false,
    bool OtherPropertyDamaged = false,
    bool OtherPersonInjured = false,
    bool NeededTowingOrRental = false,
    int? VehicleId = null,
    bool HouseDamaged = false,
    bool OtherStructuresDamaged = false,
    bool BelongingsDamaged = false,
    bool StayedElsewhere = false);
