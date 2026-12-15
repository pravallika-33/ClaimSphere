using ClaimSphere.Api.Controllers;
using ClaimSphere.Api.Models;
using ClaimSphere.Api.Services;
using ClaimSphere.Api.Tests.Helpers;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace ClaimSphere.Api.Tests;

// Regression coverage: the status-transition endpoints are pure ClaimStatus state
// machines with zero coverage interaction, and this feature must not have changed
// their behavior. These tests exercise the full New -> UnderReview -> Approved ->
// SettlementInProgress -> Closed path, plus the MoreInfoRequired detour, exactly as
// they worked before ClaimCoverage existed.
public class ClaimsControllerWorkflowTests
{
    private static ClaimsController BuildController(Data.ApplicationDbContext context, TestSeed seed, string role = "Adjuster")
    {
        return TestClaimsController.Build(context, TestPrincipal.ForEmployee(seed.Adjuster.Id, role));
    }

    private static async Task<Claim> SeedClaimAsync(Data.ApplicationDbContext context, TestSeed seed, ClaimStatus status)
    {
        var claim = new Claim
        {
            Auto = new AutoClaimDetails { Vehicle = seed.VehicleA },
            ClaimNumber = "CLM-TEST-WF",
            Policy = seed.PolicyA,
            Customer = seed.CustomerA,
            Department = seed.Department,
            // Workflow actions require the acting adjuster to be the assigned one.
            AssignedEmployee = seed.Adjuster,
            IncidentType = IncidentType.CollisionWithVehicleOrObject,
            IncidentTypeLabel = "Collision",
            IncidentDescription = "Test",
            IncidentDate = new DateOnly(2026, 9, 1),
            IncidentTime = new TimeOnly(9, 0),
            IncidentLocation = "123 Test St",
            EstimatedLossAmount = 2000m,
            PoliceReportStatus = PoliceReportStatus.Available,
            Status = status,
            Severity = ClaimSeverity.Low,
        };
        context.Claims.Add(claim);
        context.ClaimCoverages.Add(new ClaimCoverage { Claim = claim, PolicyCoverage = seed.PolicyACollision });
        await context.SaveChangesAsync();
        return claim;
    }

    [Fact]
    public async Task FullHappyPathWorkflow_StillWorksEndToEnd()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var controller = BuildController(context, seed);
        var claim = await SeedClaimAsync(context, seed, ClaimStatus.New);

        Assert.IsType<OkObjectResult>(await controller.StartReview(claim.Id));
        Assert.Equal(ClaimStatus.UnderReview, (await context.Claims.FindAsync(claim.Id))!.Status);

        // Approval requires completed verification and a finalized evaluation.
        Assert.IsType<OkObjectResult>(await controller.CompleteVerification(claim.Id));
        await TestEvaluation.FinalizeSingleLineAsync(context, controller, claim, 1450m);
        Assert.IsType<OkObjectResult>(await controller.Approve(claim.Id,
            new ApproveClaimRequest(DecisionType.Full, "Your claim is approved.", "All damage supported.")));
        Assert.Equal(ClaimStatus.Approved, (await context.Claims.FindAsync(claim.Id))!.Status);

        Assert.IsType<OkObjectResult>(await controller.StartSettlement(claim.Id));
        Assert.Equal(ClaimStatus.SettlementInProgress, (await context.Claims.FindAsync(claim.Id))!.Status);

        // A settled claim closes only once the settlement is recorded.
        Assert.IsType<BadRequestObjectResult>(await controller.CloseClaim(claim.Id));
        var approved = (await context.ClaimSettlements.SingleAsync()).ApprovedAmount;
        Assert.IsType<OkObjectResult>(await controller.RecordSettlement(claim.Id,
            new RecordSettlementRequest(approved, SettlementMethod.BankTransfer, "PAY-1", null)));

        Assert.IsType<OkObjectResult>(await controller.CloseClaim(claim.Id));
        var closed = await context.Claims.FindAsync(claim.Id);
        Assert.Equal(ClaimStatus.Closed, closed!.Status);
        Assert.NotNull(closed.ClosedAt);

        // The coverage link created at submission must survive the whole workflow untouched.
        Assert.Single(await context.ClaimCoverages.Where(cc => cc.ClaimId == claim.Id).ToListAsync());
    }

    [Fact]
    public async Task DenyPath_StillWorks()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var controller = BuildController(context, seed);
        var claim = await SeedClaimAsync(context, seed, ClaimStatus.UnderReview);

        Assert.IsType<OkObjectResult>(await controller.Deny(claim.Id, new DenyClaimRequest("Not covered under this policy.", "Coverage not included.")));
        var denied = await context.Claims.FindAsync(claim.Id);
        Assert.Equal(ClaimStatus.Denied, denied!.Status);
        Assert.Equal("Not covered under this policy.", denied.DecisionReason);
    }

    [Fact]
    public async Task DenyWithoutReason_IsRejected()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var controller = BuildController(context, seed);
        var claim = await SeedClaimAsync(context, seed, ClaimStatus.UnderReview);

        var result = await controller.Deny(claim.Id, new DenyClaimRequest("", "Internal note."));

        Assert.IsType<BadRequestObjectResult>(result);
        Assert.Equal(ClaimStatus.UnderReview, (await context.Claims.FindAsync(claim.Id))!.Status);
    }

    [Fact]
    public async Task RequestMoreInfoThenResume_StillWorks()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var controller = BuildController(context, seed);
        var claim = await SeedClaimAsync(context, seed, ClaimStatus.UnderReview);

        var requestResult = await controller.RequestMoreInfo(claim.Id, new RequestMoreInfoRequest("Please send a repair estimate.", null));
        Assert.IsType<OkObjectResult>(requestResult);
        Assert.Equal(ClaimStatus.MoreInfoRequired, (await context.Claims.FindAsync(claim.Id))!.Status);
        Assert.Single(context.InformationRequests.Where(r => r.ClaimId == claim.Id));

        Assert.IsType<OkObjectResult>(await controller.ResumeReview(claim.Id));
        Assert.Equal(ClaimStatus.UnderReview, (await context.Claims.FindAsync(claim.Id))!.Status);
    }

    [Fact]
    public async Task InvalidTransition_IsStillRejected()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var controller = BuildController(context, seed);
        // New -> Approve directly (skipping start-review) must still be rejected.
        var claim = await SeedClaimAsync(context, seed, ClaimStatus.New);

        var result = await controller.Approve(claim.Id, new ApproveClaimRequest(DecisionType.Full, "Approved.", "Internal."));

        Assert.IsType<BadRequestObjectResult>(result);
        Assert.Equal(ClaimStatus.New, (await context.Claims.FindAsync(claim.Id))!.Status);
    }
}
