using ClaimSphere.Api.Controllers;
using ClaimSphere.Api.Models;
using ClaimSphere.Api.Services;
using ClaimSphere.Api.Tests.Helpers;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Xunit;

namespace ClaimSphere.Api.Tests;

public class PayableCalculatorTests
{
    [Theory]
    // supported, deductible, limit, expected after-deductible, limit applied, expected payable
    [InlineData(1450, 500, 15000, 950, false, 950)]      // above deductible, below limit
    [InlineData(400, 500, 15000, 0, false, 0)]           // below deductible -> $0
    [InlineData(500, 500, 15000, 0, false, 0)]           // exactly the deductible -> $0
    [InlineData(20000, 500, 15000, 19500, true, 15000)]  // capped at the coverage limit
    [InlineData(1250.555, 500, 15000, 750.56, false, 750.56)] // rounded to cents
    public void Calculate_AppliesDeductibleThenLimit(
        decimal supported, decimal deductible, decimal limit, decimal afterDeductible, bool limitApplied, decimal payable)
    {
        var result = PayableCalculator.Calculate(supported, deductible, limit);

        Assert.Equal(afterDeductible, result.AfterDeductible);
        Assert.Equal(limitApplied, result.LimitApplied);
        Assert.Equal(payable, result.Payable);
    }

    [Theory]
    [InlineData(CoverageType.Collision, true)]
    [InlineData(CoverageType.Comprehensive, true)]
    [InlineData(CoverageType.PropertyDamageLiability, false)]
    [InlineData(CoverageType.BodilyInjuryLiability, false)]
    [InlineData(CoverageType.RoadsideMobility, false)]
    public void OnlyCollisionAndComprehensive_AreSupportedInV1(CoverageType type, bool supported) =>
        Assert.Equal(supported, PayableCalculator.IsSupported(type));
}

// Finalizing a line-item evaluation (Evaluation design §4, §14, §15, §20): prerequisites,
// the total-loss guardrail, server-written totals, and the customer-safe reduction summary.
public class ClaimEvaluationTests
{
    private static (Claim Claim, ClaimCoverage Collision, ClaimCoverage Roadside) SeedClaim(
        Data.ApplicationDbContext context, TestSeed seed, ClaimStatus status = ClaimStatus.UnderReview, bool verified = true)
    {
        var claim = new Claim
        {
            Auto = new AutoClaimDetails { Vehicle = seed.VehicleA },
            ClaimNumber = "CLM-TEST-EVAL",
            Policy = seed.PolicyA, // Standard, value $30,000 -> total-loss flag at $22,500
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
            Status = status,
            Severity = ClaimSeverity.Low,
            VerificationCompletedAt = verified ? DateTime.UtcNow : null,
        };
        var collision = new ClaimCoverage { Claim = claim, PolicyCoverage = seed.PolicyACollision }; // $500 deductible, $15,000 limit
        var roadside = new ClaimCoverage { Claim = claim, PolicyCoverage = seed.PolicyARoadside };
        context.Claims.Add(claim);
        context.ClaimCoverages.AddRange(collision, roadside);
        context.SaveChanges();
        return (claim, collision, roadside);
    }

    private static ClaimsController Adjuster(Data.ApplicationDbContext context, TestSeed seed) =>
        TestClaimsController.Build(context, TestPrincipal.ForEmployee(seed.Adjuster.Id, "Adjuster"));

    private static EvaluationLineRequest Line(string description, RepairCategory? category, decimal estimate,
        EvaluationLineStatus status = EvaluationLineStatus.Supported, decimal? supported = null,
        string? reason = null, string? overrideReason = null) =>
        new(null, description, category, estimate, status, supported, reason, overrideReason, null);

    private static async Task AddLine(ClaimsController controller, Claim claim, EvaluationLineRequest line) =>
        Assert.IsType<OkObjectResult>(await controller.AddEvaluationLine(claim.Id, line));

    private static Task<IActionResult> Finalize(ClaimsController controller, Claim claim, string? note = null) =>
        controller.FinalizeEvaluation(claim.Id, new FinalizeEvaluationRequest(note));

    private static string Error(IActionResult result) => (string)Assert.IsType<BadRequestObjectResult>(result).Value!;

    private static async Task<ClaimEvaluationResult> Get(ClaimsController controller, Claim claim) =>
        Assert.IsType<ClaimEvaluationResult>(Assert.IsType<OkObjectResult>(await controller.GetEvaluation(claim.Id)).Value);

    [Fact]
    public async Task Finalize_WritesServerTotals_OntoCoverageAndClaim_AndLogs()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var (claim, collision, _) = SeedClaim(context, seed);
        var controller = Adjuster(context, seed);
        TestEvaluation.AddRepairEstimate(context, claim.Id);
        await AddLine(controller, claim, Line("Bumper", RepairCategory.BodyExterior, 1200m));
        await AddLine(controller, claim, Line("Windshield", RepairCategory.Glass, 1800m)); // capped at $1,500

        var result = Assert.IsType<ClaimEvaluationResult>(Assert.IsType<OkObjectResult>(await Finalize(controller, claim)).Value);

        var evaluation = Assert.Single(result.Evaluations);
        Assert.Equal(EvaluationStatus.Finalized, evaluation.Status);
        Assert.NotNull(evaluation.FinalizedAt);
        Assert.Equal(DecisionType.Full, result.DerivedDecisionType);
        Assert.Equal(2200m, result.TotalPayable); // 2,700 supported - 500 deductible

        var coverage = (await context.ClaimCoverages.FindAsync(collision.Id))!;
        Assert.Equal(3000m, coverage.VerifiedEstimateAmount);
        Assert.Equal(2700m, coverage.SupportedLossAmount);
        Assert.Equal(2200m, coverage.PayableAmount);
        Assert.Null(coverage.ReductionReason);
        var saved = (await context.Claims.FindAsync(claim.Id))!;
        Assert.Equal(2200m, saved.PayableAmount);
        Assert.NotNull(saved.EvaluationCompletedAt);
        Assert.Equal(seed.Adjuster.Id, context.ClaimEvaluations.Single().FinalizedByEmployeeId);
        Assert.Single(context.ActivityLogs, a => a.Action == ActivityAction.EvaluationFinalized);
    }

    [Fact]
    public async Task Finalize_WithReductions_IsPartial_AndShowsCustomersOnlyAGeneralSummary()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var (claim, collision, _) = SeedClaim(context, seed);
        var controller = Adjuster(context, seed);
        TestEvaluation.AddRepairEstimate(context, claim.Id);
        await AddLine(controller, claim, Line("Bumper", RepairCategory.BodyExterior, 1450m, EvaluationLineStatus.Reduced, 1250m,
            "Tail lamp damage predates incident."));
        await AddLine(controller, claim, Line("Oil change", null, 120m, EvaluationLineStatus.Unsupported,
            reason: "Routine maintenance."));

        var result = Assert.IsType<ClaimEvaluationResult>(Assert.IsType<OkObjectResult>(await Finalize(controller, claim)).Value);

        Assert.Equal(DecisionType.Partial, result.DerivedDecisionType);
        Assert.Equal(750m, result.TotalPayable);
        var coverage = (await context.ClaimCoverages.FindAsync(collision.Id))!;
        Assert.Equal(ClaimEvaluationService.CustomerReductionSummary, coverage.ReductionReason);
        Assert.DoesNotContain("predates", coverage.ReductionReason);
    }

    [Fact]
    public async Task Finalize_AboveLimit_IsCappedAtTheCoverageLimit()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var (claim, _, _) = SeedClaim(context, seed);
        var controller = Adjuster(context, seed);
        TestEvaluation.AddRepairEstimate(context, claim.Id);
        await AddLine(controller, claim, Line("Frame straightening", null, 16000m, supported: 16000m,
            overrideReason: "Structural repair documented in the estimate."));

        Assert.IsType<OkObjectResult>(await Finalize(controller, claim));

        Assert.Equal(15000m, (await context.Claims.FindAsync(claim.Id))!.PayableAmount);
    }

    [Fact]
    public async Task Finalize_RequiresARepairEstimateDocument()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var (claim, _, _) = SeedClaim(context, seed);
        var controller = Adjuster(context, seed);
        await AddLine(controller, claim, Line("Bumper", RepairCategory.BodyExterior, 1200m));

        Assert.Contains("Repair Estimate", Error(await Finalize(controller, claim)));
        Assert.Null((await context.Claims.FindAsync(claim.Id))!.EvaluationCompletedAt);
    }

    [Fact]
    public async Task Finalize_IsBlocked_ByNeedsReviewLines_AndByHavingNoLines()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var (claim, _, _) = SeedClaim(context, seed);
        var controller = Adjuster(context, seed);
        TestEvaluation.AddRepairEstimate(context, claim.Id);

        Assert.Contains("Add the repair lines", Error(await Finalize(controller, claim)));

        await AddLine(controller, claim, Line("Bumper", RepairCategory.BodyExterior, 1200m));
        await AddLine(controller, claim, Line("Sensor", RepairCategory.CalibrationElectronics, 600m, EvaluationLineStatus.NeedsReview));
        Assert.Contains("Needs Review", Error(await Finalize(controller, claim)));
        Assert.Equal(EvaluationStatus.Draft, context.ClaimEvaluations.Single().Status);
    }

    [Fact]
    public async Task Finalize_IsBlocked_ByUnreviewedDocuments_AndOpenInformationRequests()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var (claim, _, _) = SeedClaim(context, seed);
        var controller = Adjuster(context, seed);
        TestEvaluation.AddRepairEstimate(context, claim.Id);
        await AddLine(controller, claim, Line("Bumper", RepairCategory.BodyExterior, 1200m));

        var photo = new ClaimDocument
        {
            ClaimId = claim.Id, DocumentType = ClaimDocumentType.DamagePhoto, FileName = "p.jpg", StoragePath = "x",
        };
        context.ClaimDocuments.Add(photo);
        context.InformationRequests.Add(new InformationRequest
        {
            ClaimId = claim.Id, RequestedByEmployeeId = seed.Adjuster.Id, Message = "More photos?", Status = InformationRequestStatus.Open,
        });
        context.SaveChanges();

        var error = Error(await Finalize(controller, claim));
        Assert.Contains("not yet reviewed", error);
        Assert.Contains("still open", error);
    }

    [Fact]
    public async Task PotentialTotalLoss_IsFlagged_AndBlocksFinalization()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var (claim, _, _) = SeedClaim(context, seed);
        var controller = Adjuster(context, seed);
        TestEvaluation.AddRepairEstimate(context, claim.Id);
        // Exactly 75% of the $30,000 vehicle value.
        await AddLine(controller, claim, Line("Full body rebuild", null, 22500m, supported: 22500m,
            overrideReason: "Extensive documented structural damage."));

        var before = await Get(controller, claim);
        Assert.True(Assert.Single(before.Evaluations).IsPotentialTotalLoss);
        Assert.False(before.CanFinalize);
        Assert.Contains(before.FinalizeBlockers, b => b.Contains("Potential Total Loss"));

        Assert.Contains("Potential Total Loss", Error(await Finalize(controller, claim)));
        Assert.Null((await context.Claims.FindAsync(claim.Id))!.EvaluationCompletedAt);
    }

    [Fact]
    public async Task JustBelowTheThreshold_IsNotATotalLoss()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var (claim, _, _) = SeedClaim(context, seed);
        var controller = Adjuster(context, seed);
        TestEvaluation.AddRepairEstimate(context, claim.Id);
        await AddLine(controller, claim, Line("Body rebuild", null, 22499m, supported: 22499m,
            overrideReason: "Documented structural damage."));

        Assert.False(Assert.Single((await Get(controller, claim)).Evaluations).IsPotentialTotalLoss);
        Assert.IsType<OkObjectResult>(await Finalize(controller, claim));
    }

    [Fact]
    public async Task FinalizedEvaluation_CannotBeEditedOrFinalizedAgain()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var (claim, _, _) = SeedClaim(context, seed);
        var controller = Adjuster(context, seed);
        await TestEvaluation.FinalizeSingleLineAsync(context, controller, claim, 1200m);
        var lineId = context.EvaluationLineItems.Single().Id;

        Assert.Contains("start a revision", Error(await controller.AddEvaluationLine(claim.Id, Line("Lamp", RepairCategory.Lighting, 300m))));
        Assert.Contains("start a revision", Error(await controller.UpdateEvaluationLine(claim.Id, lineId, Line("Bumper", RepairCategory.BodyExterior, 900m))));
        Assert.Contains("start a revision", Error(await controller.DeleteEvaluationLine(claim.Id, lineId)));
        Assert.Contains("already finalized", Error(await Finalize(controller, claim)));
        Assert.False((await Get(controller, claim)).CanEdit);
    }

    [Fact]
    public async Task Finalize_OverwritesAnyStoredPayable_AndAcceptsNoAmounts()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var (claim, collision, _) = SeedClaim(context, seed);
        // A tampered/stale payable already stored is replaced by the computed value.
        collision.PayableAmount = 99999m;
        claim.PayableAmount = 99999m;
        context.SaveChanges();

        await TestEvaluation.FinalizeSingleLineAsync(context, Adjuster(context, seed), claim, 1450m);

        Assert.Equal(950m, (await context.ClaimCoverages.FindAsync(collision.Id))!.PayableAmount);
        Assert.Equal(950m, (await context.Claims.FindAsync(claim.Id))!.PayableAmount);
        Assert.Equal(new[] { "EvaluationNote" }, typeof(FinalizeEvaluationRequest).GetProperties().Select(p => p.Name));
        Assert.DoesNotContain(typeof(EvaluationLineRequest).GetProperties(),
            p => p.Name.Contains("Payable") || p.Name.Contains("Benchmark") || p.Name.Contains("Suggested") || p.Name == "IsOverride");
    }

    [Fact]
    public async Task Finalize_EvaluationNote_IsStoredAsInternalClaimNote()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var (claim, _, _) = SeedClaim(context, seed);
        var controller = Adjuster(context, seed);
        TestEvaluation.AddRepairEstimate(context, claim.Id);
        await AddLine(controller, claim, Line("Bumper", RepairCategory.BodyExterior, 1200m));

        Assert.IsType<OkObjectResult>(await Finalize(controller, claim, "All damage consistent."));

        Assert.Single(context.ClaimNotes, n => n.ClaimId == claim.Id && n.Text.Contains("All damage consistent."));
    }

    [Fact]
    public async Task RoadsideCoverage_IsListedAsNotEvaluable_AndDoesNotBlockFinalize()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var (claim, _, _) = SeedClaim(context, seed);
        var controller = Adjuster(context, seed);

        var evaluation = await Get(controller, claim);
        Assert.False(evaluation.Coverages.Single(c => c.CoverageType == CoverageType.RoadsideMobility).IsEvaluable);
        Assert.True(evaluation.Coverages.Single(c => c.CoverageType == CoverageType.Collision).IsEvaluable);

        await TestEvaluation.FinalizeSingleLineAsync(context, controller, claim, 1200m);
        Assert.NotNull((await context.Claims.FindAsync(claim.Id))!.EvaluationCompletedAt);
    }

    [Fact]
    public async Task Finalize_IsRejected_BeforeVerification_OrWhenNotUnderReview()
    {
        using var unverifiedContext = TestDb.Create();
        var unverifiedSeed = TestSeed.Build(unverifiedContext);
        var unverified = SeedClaim(unverifiedContext, unverifiedSeed, verified: false);
        Assert.Contains("verification", Error(await Finalize(Adjuster(unverifiedContext, unverifiedSeed), unverified.Claim)));

        using var pausedContext = TestDb.Create();
        var pausedSeed = TestSeed.Build(pausedContext);
        var paused = SeedClaim(pausedContext, pausedSeed, status: ClaimStatus.MoreInfoRequired);
        Assert.Contains("Under Review", Error(await Finalize(Adjuster(pausedContext, pausedSeed), paused.Claim)));
    }

    [Fact]
    public async Task Evaluation_IsForbiddenForUnassignedAdjusterAndCustomer()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var (claim, _, _) = SeedClaim(context, seed);

        var other = TestClaimsController.Build(context, TestPrincipal.ForEmployee(999, "Adjuster"));
        Assert.Equal(StatusCodes.Status403Forbidden, Assert.IsType<ObjectResult>(await Finalize(other, claim)).StatusCode);
        Assert.Equal(StatusCodes.Status403Forbidden, Assert.IsType<ObjectResult>(await other.GetEvaluation(claim.Id)).StatusCode);

        var customer = TestClaimsController.Build(context, TestPrincipal.ForCustomer(seed.CustomerA.Id));
        Assert.Equal(StatusCodes.Status403Forbidden, Assert.IsType<ObjectResult>(await Finalize(customer, claim)).StatusCode);
        Assert.Equal(StatusCodes.Status403Forbidden, Assert.IsType<ObjectResult>(await customer.GetEvaluation(claim.Id)).StatusCode);
    }
}
