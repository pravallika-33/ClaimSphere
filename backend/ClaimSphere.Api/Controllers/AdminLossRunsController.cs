using ClaimSphere.Api.Models;
using ClaimSphere.Api.Services.LossRuns;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ClaimSphere.Api.Controllers;

// Stage 7: loss runs for the admin. A policy's or customer's claims history as of a date, on screen or as CSV.
[ApiController]
[Route("api/admin/loss-runs")]
[Authorize(Roles = "Admin")]
public class AdminLossRunsController : ControllerBase
{
    private readonly LossRunService _lossRuns;

    public AdminLossRunsController(LossRunService lossRuns)
    {
        _lossRuns = lossRuns;
    }

    // The search box: up to 8 policies (for=policy) or customers (for=customer) matching what was typed.
    [HttpGet("search")]
    public async Task<IActionResult> Search([FromQuery(Name = "for")] string? forWhat, [FromQuery] string? q) =>
        Ok(await _lossRuns.SearchAsync(forWhat == "customer", q));

    [HttpGet]
    public async Task<IActionResult> Get([FromQuery] LossRunQuery query) =>
        await _lossRuns.BuildAsync(query) is { } run ? Ok(run) : NotFound(new { message = "Choose a policy or a customer." });

    [HttpGet("csv")]
    public async Task<IActionResult> Csv([FromQuery] LossRunQuery query)
    {
        if (await _lossRuns.BuildAsync(query) is not { } run) return NotFound(new { message = "Choose a policy or a customer." });
        // A byte-order mark so Excel reads the "·" and "&" in names correctly.
        var bytes = System.Text.Encoding.UTF8.GetPreamble().Concat(System.Text.Encoding.UTF8.GetBytes(LossRunService.Csv(run))).ToArray();
        return File(bytes, "text/csv", LossRunService.FileName(run));
    }
}
