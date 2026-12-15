using ClaimSphere.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ClaimSphere.Api.Controllers;

// The admin's Policies page (one page at a time), the Dashboard's numbers, and entering a new policy as the insurer issued it.
[ApiController]
[Route("api/admin")]
[Authorize(Roles = "Admin")]
public class AdminPoliciesController : ControllerBase
{
    private readonly PolicyIssueService _issue;
    private readonly PolicyAccountService _account;
    private readonly ClaimRecordService _records;

    public AdminPoliciesController(PolicyIssueService issue, PolicyAccountService account, ClaimRecordService records)
    {
        _issue = issue;
        _account = account;
        _records = records;
    }

    // Stage 8d: one page of policies, searched, filtered and sorted by the server (all settings optional).
    [HttpGet("policies")]
    public async Task<IActionResult> List([FromQuery] string? q, [FromQuery] Models.PolicyStatus? status,
        [FromQuery] bool waiting, [FromQuery] Models.ProductLine? product, [FromQuery] string? sort, [FromQuery] string? dir,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 25) =>
        Ok(await _issue.ListAsync(new AdminPolicyQuery(q, status, waiting, product, sort, dir, page, pageSize)));

    // Stage 8d: the Dashboard's numbers, counted by the server.
    [HttpGet("dashboard")]
    public async Task<IActionResult> Dashboard([FromServices] AdminDashboardService dashboard) => Ok(await dashboard.GetAsync());

    // The policy page (stage 5): terms, premiums, coverages and claims with their total cost.
    [HttpGet("policies/{id}")]
    public async Task<IActionResult> Get(int id) => await _records.GetPolicyAsync(id) is { } policy ? Ok(policy) : NotFound();

    // What the VIN says, and the policy it's already on, if any.
    [HttpGet("vehicles/decode")]
    public async Task<IActionResult> Decode([FromQuery] string? vin, [FromQuery] DateOnly? from)
    {
        var preview = await _account.PreviewVinAsync(vin);
        var insuredOn = preview.WellFormed ? await _issue.InsuredOnAsync(preview.Vin, from ?? BusinessClock.Today) : null;
        // Stage 6: a car seen before is reused rather than added again.
        var knownVehicle = preview.WellFormed && insuredOn is null ? await _issue.KnownVehicleAsync(preview.Vin) : null;
        return Ok(new { preview.Vin, preview.WellFormed, preview.CheckDigitRight, preview.Decoded, insuredOn, knownVehicle });
    }

    // Stage 6: whether the holder is already a customer (email and date of birth), for the New policy form.
    [HttpGet("holders/lookup")]
    public async Task<IActionResult> LookupHolder([FromQuery] string? email, [FromQuery] DateOnly? dateOfBirth) =>
        Ok(await _issue.LookupHolderAsync(email, dateOfBirth));

    // The coverages a product offers and the amounts to ask for each (the New policy form).
    [HttpGet("products/{product}/coverage-form")]
    public async Task<IActionResult> CoverageForm(Models.ProductLine product, [FromQuery] DateOnly? from) =>
        Ok(await _issue.CoverageFormAsync(product, from));

    [HttpPost("policies")]
    public async Task<IActionResult> Issue(IssuePolicyInput input)
    {
        var (policy, errors) = await _issue.IssueAsync(input);
        if (policy is null)
        {
            return BadRequest(new { message = errors.Values.First(), errors });
        }
        // Stage 6: issued to someone who already has a login, it's on their account straight away.
        return Ok(new { policy.Id, policy.PolicyNumber, AddedToAccount = !policy.Customer.AwaitingSignUp });
    }
}
