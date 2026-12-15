using ClaimSphere.Api.Helpers;
using ClaimSphere.Api.Models;
using ClaimSphere.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ClaimSphere.Api.Controllers;

// A customer's own policies and cars (C1, C2), and the senior adjusters' review of vehicle
// requests that didn't pass every check.
[ApiController]
public class PolicyAccountController : ControllerBase
{
    private readonly PolicyAccountService _service;

    public PolicyAccountController(PolicyAccountService service)
    {
        _service = service;
    }

    [HttpPost("api/customer/policies/link")]
    [Authorize(Roles = "Customer")]
    public async Task<IActionResult> LinkPolicy(LinkPolicyRequest request)
    {
        var error = await _service.LinkPolicyAsync(User.GetCustomerId()!.Value, request.PolicyNumber, request.DateOfBirth);
        return error is null ? Ok(new { policyNumber = request.PolicyNumber!.Trim().ToUpperInvariant() }) : BadRequest(error);
    }

    [HttpGet("api/customer/vehicles/decode")]
    [Authorize(Roles = "Customer")]
    public async Task<IActionResult> Decode([FromQuery] string? vin) => Ok(await _service.PreviewVinAsync(vin));

    [HttpPost("api/customer/vehicles")]
    [Authorize(Roles = "Customer")]
    public async Task<IActionResult> AddVehicle(AddVehicleInput request)
    {
        var (created, error) = await _service.RequestAddAsync(User.GetCustomerId()!.Value, request);
        return created is null ? BadRequest(error) : Ok((await _service.ForCustomerAsync(User.GetCustomerId()!.Value)).First(r => r.Id == created.Id));
    }

    [HttpPost("api/customer/vehicles/{policyVehicleId}/remove")]
    [Authorize(Roles = "Customer")]
    public async Task<IActionResult> RemoveVehicle(int policyVehicleId, RemoveVehicleRequest request)
    {
        var (created, error) = await _service.RequestRemoveAsync(User.GetCustomerId()!.Value, policyVehicleId, request.EndDate);
        return created is null ? BadRequest(error) : Ok((await _service.ForCustomerAsync(User.GetCustomerId()!.Value)).First(r => r.Id == created.Id));
    }

    [HttpGet("api/customer/vehicle-requests")]
    [Authorize(Roles = "Customer")]
    public async Task<IActionResult> MyRequests() => Ok(await _service.ForCustomerAsync(User.GetCustomerId()!.Value));

    [HttpGet("api/vehicle-requests")]
    [Authorize(Roles = "Adjuster")]
    public async Task<IActionResult> NeedingReview() =>
        // Only senior adjusters decide these, so others see an empty list.
        await _service.IsSeniorAsync(User.GetEmployeeId()!.Value) ? Ok(await _service.NeedingReviewAsync()) : Ok(Array.Empty<VehicleRequestDto>());

    [HttpPost("api/vehicle-requests/{id}/decide")]
    [Authorize(Roles = "Adjuster")]
    public async Task<IActionResult> Decide(int id, DecideVehicleRequest request)
    {
        var error = await _service.DecideAsync(id, request.Approve, request.Reason, User.GetEmployeeId()!.Value);
        return error is null ? Ok(await _service.NeedingReviewAsync()) : BadRequest(error);
    }
}

public record LinkPolicyRequest(string? PolicyNumber, DateOnly? DateOfBirth);

public record RemoveVehicleRequest(DateOnly? EndDate);

public record DecideVehicleRequest(bool Approve, string? Reason);
