using ClaimSphere.Api.Controllers;
using ClaimSphere.Api.Models;
using ClaimSphere.Api.Services;
using ClaimSphere.Api.Tests.Helpers;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace ClaimSphere.Api.Tests;

public class ClaimsControllerCreateClaimTests
{
    private static ClaimsController BuildController(Data.ApplicationDbContext context, int customerId)
    {
        return TestClaimsController.Build(context, TestPrincipal.ForCustomer(customerId));
    }

    // Defaults to a collision where only the customer's own vehicle was damaged.
    private static CreateClaimRequest ValidRequest(
        int policyId,
        IncidentType cause = IncidentType.CollisionWithVehicleOrObject,
        bool ownVehicleDamaged = true,
        bool otherPropertyDamaged = false,
        bool otherPersonInjured = false,
        bool neededTowingOrRental = false,
        decimal estimatedLoss = 2000m) =>
        new(
            PolicyId: policyId,
            IncidentType: cause,
            IncidentTypeLabel: "Collision",
            IncidentDescription: "Test incident.",
            IncidentDate: new DateOnly(2026, 9, 1),
            IncidentTime: new TimeOnly(10, 0),
            IncidentLocation: "123 Test St",
            EstimatedLossAmount: estimatedLoss,
            PoliceReportStatus: PoliceReportStatus.Available,
            OwnVehicleDamaged: ownVehicleDamaged,
            OtherPropertyDamaged: otherPropertyDamaged,
            OtherPersonInjured: otherPersonInjured,
            NeededTowingOrRental: neededTowingOrRental);

    private static async Task<List<int>> LinkedCoverageIds(Data.ApplicationDbContext context, int claimId) =>
        await context.ClaimCoverages.Where(cc => cc.ClaimId == claimId).Select(cc => cc.PolicyCoverageId).ToListAsync();

    [Fact]
    public async Task OwnVehicleDamagedInCollision_LinksCollision()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var controller = BuildController(context, seed.CustomerA.Id);

        var claim = TestResults.CreatedClaim(context, 
            await controller.CreateClaim(ValidRequest(seed.PolicyA.Id)));

        Assert.Equal(new List<int> { seed.PolicyACollision.Id }, await LinkedCoverageIds(context, claim.Id));
        Assert.True(claim.Auto!.OwnVehicleDamaged);
    }

    [Fact]
    public async Task OwnDamageAndTowing_LinksCollisionAndRoadside()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var controller = BuildController(context, seed.CustomerA.Id);

        var claim = TestResults.CreatedClaim(context, 
            await controller.CreateClaim(ValidRequest(seed.PolicyA.Id, neededTowingOrRental: true)));

        var links = await LinkedCoverageIds(context, claim.Id);
        Assert.Equal(2, links.Count);
        Assert.Contains(seed.PolicyACollision.Id, links);
        Assert.Contains(seed.PolicyARoadside.Id, links);
    }

    [Fact]
    public async Task MixedIncident_InjuryWithoutBodilyInjuryCoverage_IsRecorded_OnlyCollisionLinked()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var controller = BuildController(context, seed.CustomerA.Id);

        // PolicyA has no Bodily Injury coverage: the injury is kept as a fact, never linked.
        var claim = TestResults.CreatedClaim(context, 
            await controller.CreateClaim(ValidRequest(seed.PolicyA.Id, otherPersonInjured: true)));

        Assert.True(claim.Auto!.OtherPersonInjured);
        Assert.Equal(new List<int> { seed.PolicyACollision.Id }, await LinkedCoverageIds(context, claim.Id));
    }

    [Fact]
    public async Task OnlyNotIncludedCoverage_IsStillRecorded_WithNothingLinked()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var controller = BuildController(context, seed.CustomerA.Id);

        // Theft damage maps to Comprehensive, which PolicyA does not include.
        var claim = TestResults.CreatedClaim(context, 
            await controller.CreateClaim(ValidRequest(seed.PolicyA.Id, cause: IncidentType.Theft)));

        Assert.True(claim.Auto!.OwnVehicleDamaged);
        Assert.Empty(await LinkedCoverageIds(context, claim.Id));
    }

    [Fact]
    public async Task NotSureCause_OwnDamage_ReachesTheAdjuster_WithNoAutomaticCoverage()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var controller = BuildController(context, seed.CustomerA.Id);

        var claim = TestResults.CreatedClaim(context, 
            await controller.CreateClaim(ValidRequest(seed.PolicyA.Id, cause: IncidentType.OtherOrNotSure)));

        Assert.Empty(await LinkedCoverageIds(context, claim.Id));
    }

    [Fact]
    public async Task NothingReported_IsRejected()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var controller = BuildController(context, seed.CustomerA.Id);

        var result = await controller.CreateClaim(ValidRequest(seed.PolicyA.Id, ownVehicleDamaged: false));

        var badRequest = Assert.IsType<BadRequestObjectResult>(result);
        Assert.Contains("what happened", badRequest.Value!.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.Empty(await context.Claims.ToListAsync());
    }

    [Fact]
    public async Task IncidentDateOutsidePolicyPeriod_IsRejected()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var controller = BuildController(context, seed.CustomerA.Id);

        // PolicyA's coverage period is 2026-01-01 to 2026-12-31.
        var request = ValidRequest(seed.PolicyA.Id) with
        {
            IncidentDate = new DateOnly(2025, 12, 31),
        };

        var result = await controller.CreateClaim(request);

        var badRequest = Assert.IsType<BadRequestObjectResult>(result);
        Assert.Contains("outside policy", badRequest.Value!.ToString());
        Assert.Empty(await context.Claims.ToListAsync());
    }

    [Fact]
    public async Task CustomerCannotSubmitAgainstAnotherCustomersPolicy()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        // CustomerA acting, but targeting PolicyB (owned by CustomerB).
        var controller = BuildController(context, seed.CustomerA.Id);

        var result = await controller.CreateClaim(
            ValidRequest(seed.PolicyB.Id));

        var badRequest = Assert.IsType<BadRequestObjectResult>(result);
        Assert.Contains("does not belong to customer", badRequest.Value!.ToString());
        Assert.Empty(await context.Claims.ToListAsync());
    }

    [Theory]
    [InlineData(2999.99, ClaimSeverity.Low)]
    [InlineData(3000, ClaimSeverity.Medium)]
    [InlineData(9999.99, ClaimSeverity.Medium)]
    [InlineData(10000, ClaimSeverity.High)]
    public async Task ExistingSeverityCalculation_StillWorks(decimal estimatedLoss, ClaimSeverity expected)
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var controller = BuildController(context, seed.CustomerA.Id);

        var result = await controller.CreateClaim(
            ValidRequest(seed.PolicyA.Id, estimatedLoss: estimatedLoss));

        var created = Assert.IsType<CreatedResult>(result);
        var claim = TestResults.CreatedClaim(context, created);
        Assert.Equal(expected, claim.Severity);
    }

    [Fact]
    public async Task ExistingAssignmentLogic_StillAssignsAnAdjuster()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var controller = BuildController(context, seed.CustomerA.Id);

        // Available police report -> initial status New -> AssignmentService should run.
        var result = await controller.CreateClaim(
            ValidRequest(seed.PolicyA.Id));

        var created = Assert.IsType<CreatedResult>(result);
        var claim = TestResults.CreatedClaim(context, created);

        Assert.Equal(ClaimStatus.New, claim.Status);
        Assert.Equal(seed.Adjuster.Id, claim.AssignedEmployeeId);
    }
}
