using ClaimSphere.Api.Controllers;
using ClaimSphere.Api.Models;
using ClaimSphere.Api.Services;
using ClaimSphere.Api.Tests.Helpers;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Xunit;

namespace ClaimSphere.Api.Tests;

// Decision gate: approval needs verification + a finalized, current evaluation, no open
// requests, both texts, a payable > 0 and a Full/Partial type matching the evaluation; denial needs the texts
// and no open requests. Internal notes never land in the customer-visible DecisionReason.
public class ClaimDecisionTests
{
    private static (Claim Claim, ClaimCoverage Collision) SeedClaim(Data.ApplicationDbContext context, TestSeed seed, bool withRental = false)
    {
        var claim = new Claim
        {
            Auto = new AutoClaimDetails { Vehicle = seed.VehicleA },
            ClaimNumber = "CLM-TEST-DEC",
            Policy = seed.PolicyA,
            Customer = seed.CustomerA,
            Department = seed.Department,
            AssignedEmployee = seed.Adjuster,
            IncidentType = IncidentType.CollisionWithVehicleOrObject,
            IncidentTypeLabel = "Collision",
            IncidentDescription = "Test",
            IncidentDate = new DateOnly(2026, 9, 1),
            IncidentTime = new TimeOnly(9, 0),
            IncidentLocation = "123 Test St",
            EstimatedLossAmount = 1500m,
            PoliceReportStatus = PoliceReportStatus.Available,
            Status = ClaimStatus.UnderReview,
            Severity = ClaimSeverity.Low,
        };
        var collision = new ClaimCoverage { Claim = claim, PolicyCoverage = seed.PolicyACollision }; // $500 deductible
        context.Claims.Add(claim);
        context.ClaimCoverages.Add(collision);
        if (withRental)
        {
            context.ClaimCoverages.Add(new ClaimCoverage { Claim = claim, PolicyCoverage = seed.PolicyARoadside });
        }
        context.SaveChanges();
        return (claim, collision);
    }

    private static ClaimsController Adjuster(Data.ApplicationDbContext context, TestSeed seed) =>
        TestClaimsController.Build(context, TestPrincipal.ForEmployee(seed.Adjuster.Id, "Adjuster"));

    // Verification, then a one-line evaluation finalized through the real endpoints.
    private static async Task VerifyAndEvaluate(Data.ApplicationDbContext context, ClaimsController controller, Claim claim,
        decimal estimate, decimal supported, string? reason = null)
    {
        Assert.IsType<OkObjectResult>(await controller.CompleteVerification(claim.Id));
        await TestEvaluation.FinalizeSingleLineAsync(context, controller, claim, estimate, supported, reason);
    }

    private static ApproveClaimRequest Approve(DecisionType type) =>
        new(type, "Your collision claim has been approved.", "All damage consistent with the incident.");

    private static string Error(IActionResult result) => (string)Assert.IsType<BadRequestObjectResult>(result).Value!;

    [Fact]
    public async Task FullApproval_Succeeds_AndKeepsInternalNoteOutOfDecisionReason()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var (claim, _) = SeedClaim(context, seed);
        var controller = Adjuster(context, seed);
        await VerifyAndEvaluate(context, controller, claim, 1450m, 1450m);

        Assert.IsType<OkObjectResult>(await controller.Approve(claim.Id, Approve(DecisionType.Full)));

        var saved = await context.Claims.FindAsync(claim.Id);
        Assert.Equal(ClaimStatus.Approved, saved!.Status);
        Assert.Equal(DecisionType.Full, saved.DecisionType);
        Assert.Equal(950m, saved.PayableAmount);
        Assert.Equal("Your collision claim has been approved.", saved.DecisionReason);
        Assert.DoesNotContain("consistent with the incident", saved.DecisionReason);
        Assert.Single(context.ClaimNotes, n => n.ClaimId == claim.Id && n.Text.Contains("All damage consistent with the incident."));
        Assert.Single(context.ActivityLogs, a => a.Action == ActivityAction.ClaimDecisionMade && a.Reason == "Full approval, payable 950.00");
    }

    [Fact]
    public async Task PartialApproval_IsRequired_WhenSupportedLossWasReduced()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var (claim, _) = SeedClaim(context, seed);
        var controller = Adjuster(context, seed);
        await VerifyAndEvaluate(context, controller, claim, 1450m, 1250m, "Tail lamp damage predates incident.");

        Assert.Contains("Partial Approval", Error(await controller.Approve(claim.Id, Approve(DecisionType.Full))));
        Assert.IsType<OkObjectResult>(await controller.Approve(claim.Id, Approve(DecisionType.Partial)));
        Assert.Equal(DecisionType.Partial, (await context.Claims.FindAsync(claim.Id))!.DecisionType);
    }

    [Fact]
    public async Task FullApproval_ChosenAsPartial_IsRejected()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var (claim, _) = SeedClaim(context, seed);
        var controller = Adjuster(context, seed);
        await VerifyAndEvaluate(context, controller, claim, 1450m, 1450m);

        Assert.Contains("Full Approval", Error(await controller.Approve(claim.Id, Approve(DecisionType.Partial))));
    }

    [Fact]
    public async Task UnevaluatedCoverage_DoesNotForcePartial()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var (claim, _) = SeedClaim(context, seed, withRental: true);
        var controller = Adjuster(context, seed);
        await VerifyAndEvaluate(context, controller, claim, 1450m, 1450m);

        // Option (a): Full/Partial is decided from evaluated coverages only.
        Assert.IsType<OkObjectResult>(await controller.Approve(claim.Id, Approve(DecisionType.Full)));
    }

    [Fact]
    public async Task Approval_IsRejected_WithoutVerificationOrEvaluation()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var (claim, _) = SeedClaim(context, seed);
        var controller = Adjuster(context, seed);

        Assert.Contains("finalize the evaluation", Error(await controller.Approve(claim.Id, Approve(DecisionType.Full))));

        await controller.CompleteVerification(claim.Id);
        Assert.Contains("finalize the evaluation", Error(await controller.Approve(claim.Id, Approve(DecisionType.Full))));

        // A draft evaluation with lines is not enough — it must be finalized.
        TestEvaluation.AddRepairEstimate(context, claim.Id);
        Assert.IsType<OkObjectResult>(await controller.AddEvaluationLine(claim.Id, new EvaluationLineRequest(
            null, "Body repair", RepairCategory.BodyExterior, 1450m, EvaluationLineStatus.Supported, null, null, null, null)));
        Assert.Contains("finalize the evaluation", Error(await controller.Approve(claim.Id, Approve(DecisionType.Full))));
        Assert.Equal(ClaimStatus.UnderReview, (await context.Claims.FindAsync(claim.Id))!.Status);
    }

    [Fact]
    public async Task BenchmarkCapAlone_IsStillAFullApproval()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var (claim, _) = SeedClaim(context, seed);
        var controller = Adjuster(context, seed);
        // $3,000 estimate capped at the $2,500 Standard Body/Exterior benchmark: normal support.
        await VerifyAndEvaluate(context, controller, claim, 3000m, 3000m);

        Assert.Contains("Full Approval", Error(await controller.Approve(claim.Id, Approve(DecisionType.Partial))));
        Assert.IsType<OkObjectResult>(await controller.Approve(claim.Id, Approve(DecisionType.Full)));
        Assert.Equal(2000m, (await context.Claims.FindAsync(claim.Id))!.PayableAmount);
    }

    [Fact]
    public async Task Approval_WithZeroPayable_IsBlocked_AsDeferred()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var (claim, _) = SeedClaim(context, seed);
        var controller = Adjuster(context, seed);
        await VerifyAndEvaluate(context, controller, claim, 400m, 400m); // below the $500 deductible

        Assert.Contains("$0", Error(await controller.Approve(claim.Id, Approve(DecisionType.Full))));
        Assert.Equal(ClaimStatus.UnderReview, (await context.Claims.FindAsync(claim.Id))!.Status);
    }

    [Fact]
    public async Task Decisions_RequireBothTexts()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var (claim, _) = SeedClaim(context, seed);
        var controller = Adjuster(context, seed);
        await VerifyAndEvaluate(context, controller, claim, 1450m, 1450m);

        Assert.Contains("customer-facing", Error(await controller.Approve(claim.Id, new ApproveClaimRequest(DecisionType.Full, " ", "Note"))));
        Assert.Contains("internal", Error(await controller.Approve(claim.Id, new ApproveClaimRequest(DecisionType.Full, "Text", null))));
        Assert.Contains("customer-facing", Error(await controller.Deny(claim.Id, new DenyClaimRequest(null, "Note"))));
        Assert.Contains("internal", Error(await controller.Deny(claim.Id, new DenyClaimRequest("Text", ""))));
        Assert.Empty(context.ActivityLogs.Where(a => a.Action == ActivityAction.ClaimDecisionMade));
    }

    [Fact]
    public async Task Decisions_AreBlocked_ByOpenInformationRequest()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var (claim, _) = SeedClaim(context, seed);
        var controller = Adjuster(context, seed);
        await VerifyAndEvaluate(context, controller, claim, 1450m, 1450m);
        context.InformationRequests.Add(new InformationRequest
        {
            ClaimId = claim.Id, RequestedByEmployeeId = seed.Adjuster.Id, Message = "Photos?", Status = InformationRequestStatus.Open,
        });
        context.SaveChanges();

        Assert.Contains("still open", Error(await controller.Approve(claim.Id, Approve(DecisionType.Full))));
        Assert.Contains("still open", Error(await controller.Deny(claim.Id, new DenyClaimRequest("Denied.", "Internal."))));
    }

    [Fact]
    public async Task Denial_DoesNotRequireEvaluation_AndClearsDecisionType()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var (claim, _) = SeedClaim(context, seed);
        var controller = Adjuster(context, seed);

        Assert.IsType<OkObjectResult>(await controller.Deny(claim.Id, new DenyClaimRequest("Not covered.", "Coverage excluded.")));

        var saved = await context.Claims.FindAsync(claim.Id);
        Assert.Equal(ClaimStatus.Denied, saved!.Status);
        Assert.Null(saved.DecisionType);
        Assert.Equal("Not covered.", saved.DecisionReason);
        Assert.Single(context.ClaimNotes, n => n.Text.Contains("Coverage excluded."));
    }

    [Fact]
    public async Task Decisions_ByUnassignedAdjuster_AreForbidden()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var (claim, _) = SeedClaim(context, seed);
        await VerifyAndEvaluate(context, Adjuster(context, seed), claim, 1450m, 1450m);
        var other = TestClaimsController.Build(context, TestPrincipal.ForEmployee(999, "Adjuster"));

        Assert.Equal(StatusCodes.Status403Forbidden, Assert.IsType<ObjectResult>(await other.Approve(claim.Id, Approve(DecisionType.Full))).StatusCode);
        Assert.Equal(StatusCodes.Status403Forbidden, Assert.IsType<ObjectResult>(await other.Deny(claim.Id, new DenyClaimRequest("x", "y"))).StatusCode);
    }
}
