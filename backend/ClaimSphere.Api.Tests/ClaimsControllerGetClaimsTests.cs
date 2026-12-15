using ClaimSphere.Api.Controllers;
using ClaimSphere.Api.Models;
using ClaimSphere.Api.Services;
using ClaimSphere.Api.Tests.Helpers;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Xunit;

namespace ClaimSphere.Api.Tests;

public class ClaimsControllerGetClaimsTests
{
    private static ClaimsController BuildController(Data.ApplicationDbContext context, int customerId)
    {
        return TestClaimsController.Build(context, TestPrincipal.ForCustomer(customerId));
    }

    [Fact]
    public async Task GetClaims_ReturnsPolicyAndCoverageInformation()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);

        context.Claims.Add(new Claim
        {
            Auto = new AutoClaimDetails { Vehicle = seed.VehicleA },
            ClaimNumber = "CLM-TEST-1",
            Policy = seed.PolicyA,
            Customer = seed.CustomerA,
            Department = seed.Department,
            IncidentType = IncidentType.CollisionWithVehicleOrObject,
            IncidentTypeLabel = "Collision",
            IncidentDescription = "Test",
            IncidentDate = new DateOnly(2026, 9, 1),
            IncidentTime = new TimeOnly(9, 0),
            IncidentLocation = "Test St",
            EstimatedLossAmount = 2000m,
            PoliceReportStatus = PoliceReportStatus.Available,
            Status = ClaimStatus.New,
            Severity = ClaimSeverity.Low,
        });
        context.SaveChanges();

        var claimId = context.Claims.First().Id;
        context.ClaimCoverages.Add(new ClaimCoverage { ClaimId = claimId, PolicyCoverageId = seed.PolicyACollision.Id });
        context.SaveChanges();

        var controller = BuildController(context, seed.CustomerA.Id);
        var result = await controller.GetClaims();

        var ok = Assert.IsType<OkObjectResult>(result);
        var claims = Assert.IsAssignableFrom<IEnumerable<CustomerClaimDto>>(ok.Value).ToList();

        var claim = Assert.Single(claims);
        Assert.Equal("POL-TEST-A", claim.Policy.PolicyNumber);
        var link = Assert.Single(claim.ClaimCoverages);
        Assert.Equal(CoverageType.Collision, link.PolicyCoverage.CoverageType);
        Assert.Equal(15000m, link.PolicyCoverage.Limit);
    }

    [Fact]
    public async Task GetClaims_OnlyReturnsCallingCustomersOwnClaims()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);

        context.Claims.Add(new Claim
        {
            Auto = new AutoClaimDetails { Vehicle = seed.VehicleA },
            ClaimNumber = "CLM-TEST-A",
            Policy = seed.PolicyA,
            Customer = seed.CustomerA,
            Department = seed.Department,
            IncidentType = IncidentType.CollisionWithVehicleOrObject,
            IncidentTypeLabel = "Collision",
            IncidentDescription = "Test",
            IncidentDate = new DateOnly(2026, 9, 1),
            IncidentTime = new TimeOnly(9, 0),
            IncidentLocation = "Test St",
            EstimatedLossAmount = 1000m,
            PoliceReportStatus = PoliceReportStatus.Available,
            Status = ClaimStatus.New,
            Severity = ClaimSeverity.Low,
        });
        context.Claims.Add(new Claim
        {
            Auto = new AutoClaimDetails { Vehicle = seed.VehicleB },
            ClaimNumber = "CLM-TEST-B",
            Policy = seed.PolicyB,
            Customer = seed.CustomerB,
            Department = seed.Department,
            IncidentType = IncidentType.CollisionWithVehicleOrObject,
            IncidentTypeLabel = "Collision",
            IncidentDescription = "Test",
            IncidentDate = new DateOnly(2026, 9, 1),
            IncidentTime = new TimeOnly(9, 0),
            IncidentLocation = "Test St",
            EstimatedLossAmount = 1000m,
            PoliceReportStatus = PoliceReportStatus.Available,
            Status = ClaimStatus.New,
            Severity = ClaimSeverity.Low,
        });
        context.SaveChanges();

        var controller = BuildController(context, seed.CustomerA.Id);
        var result = await controller.GetClaims();

        var ok = Assert.IsType<OkObjectResult>(result);
        var claims = Assert.IsAssignableFrom<IEnumerable<CustomerClaimDto>>(ok.Value).ToList();

        var claim = Assert.Single(claims);
        Assert.Equal("CLM-TEST-A", claim.ClaimNumber);
    }
}
