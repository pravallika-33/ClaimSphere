using ClaimSphere.Api.Data;
using ClaimSphere.Api.Helpers;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ClaimSphere.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize]
public class PoliciesController : ControllerBase
{
    private readonly ApplicationDbContext _context;

    public PoliciesController(ApplicationDbContext context)
    {
        _context = context;
    }

    [HttpGet]
    public async Task<IActionResult> GetPolicies()
    {
        var query = _context.Policies
            .Include(p => p.Coverages)
            .Include(p => p.PolicyVehicles).ThenInclude(pv => pv.Vehicle)
            .Include(p => p.InsuredProperty)
            .Include(p => p.InsuredBusiness)
            .AsQueryable();

        if (User.IsCustomer())
        {
            query = query.Where(p => p.CustomerId == User.GetCustomerId());
        }
        else if (!User.IsAdmin() && !User.IsAdjuster())
        {
            return Ok(Array.Empty<Models.Policy>());
        }

        var policies = await query.ToListAsync();
        // The premium of each policy's latest term (stage 5).
        var ids = policies.Select(p => p.Id).ToList();
        var premiums = await _context.PolicyTerms.AsNoTracking().Where(t => ids.Contains(t.PolicyId))
            .GroupBy(t => t.PolicyId)
            .Select(g => new { PolicyId = g.Key, Premium = g.OrderByDescending(t => t.TermNumber).Select(t => t.WrittenPremium).First() })
            .ToDictionaryAsync(x => x.PolicyId, x => x.Premium);
        foreach (var policy in policies)
        {
            policy.CurrentPremium = premiums.GetValueOrDefault(policy.Id);
            policy.CanReportClaims = Services.PolicyStatusRules.CanReport(policy, Services.BusinessClock.Today);
        }
        return Ok(policies);
    }
}
