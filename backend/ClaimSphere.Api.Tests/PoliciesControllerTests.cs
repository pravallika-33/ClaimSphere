using ClaimSphere.Api.Controllers;
using ClaimSphere.Api.Models;
using ClaimSphere.Api.Tests.Helpers;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Xunit;

namespace ClaimSphere.Api.Tests;

public class PoliciesControllerTests
{
    private static PoliciesController BuildController(Data.ApplicationDbContext context, int customerId)
    {
        return new PoliciesController(context)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { User = TestPrincipal.ForCustomer(customerId) },
            },
        };
    }

    [Fact]
    public async Task CustomerSeesOnlyTheirOwnPolicies_WithTheirCoverages()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);

        var controller = BuildController(context, seed.CustomerA.Id);
        var result = await controller.GetPolicies();

        var ok = Assert.IsType<OkObjectResult>(result);
        var policies = Assert.IsAssignableFrom<IEnumerable<Policy>>(ok.Value).ToList();

        var policy = Assert.Single(policies);
        Assert.Equal("POL-TEST-A", policy.PolicyNumber);

        // Only PolicyA's 3 coverages, never PolicyB's.
        Assert.Equal(3, policy.Coverages.Count);
        Assert.DoesNotContain(policy.Coverages, c => c.PolicyId == seed.PolicyB.Id);

        var included = policy.Coverages.Where(c => c.IsIncluded).Select(c => c.CoverageType).ToList();
        Assert.Contains(CoverageType.Collision, included);
        Assert.Contains(CoverageType.RoadsideMobility, included);
        Assert.DoesNotContain(CoverageType.Comprehensive, included); // seeded as not included
    }
}
