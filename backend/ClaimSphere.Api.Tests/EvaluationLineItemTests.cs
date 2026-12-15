using ClaimSphere.Api.Controllers;
using ClaimSphere.Api.Data;
using ClaimSphere.Api.Models;
using ClaimSphere.Api.Services;
using ClaimSphere.Api.Tests.Helpers;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Xunit;

namespace ClaimSphere.Api.Tests;

// Line-item evaluation (Evaluation design §6–§14, Policy/Vehicle rules §12–§15): benchmark by
// the claim vehicle's class, suggestion = min(estimate, benchmark), line statuses with required
// reasons, server-derived overrides, and totals/payable computed only on the server.
public class EvaluationLineItemTests
{
    // Standard-class claim on PolicyA (Collision $500 deductible / $15,000 limit), or — with
    // luxury: true — the BMW X5 on PolicyB with the Policy/Vehicle §15 terms ($1,000 / $100,000).
    private static (TestSeed Seed, Claim Claim, ClaimCoverage Collision) Setup(
        ApplicationDbContext context, bool luxury = false, ClaimStatus status = ClaimStatus.UnderReview, bool verified = true)
    {
        var seed = TestSeed.Build(context);

        if (luxury)
        {
            seed.PolicyBCollision.Deductible = 1000m;
            seed.PolicyBCollision.Limit = 100000m;
        }

        var claim = new Claim
        {
            Auto = new AutoClaimDetails { Vehicle = luxury ? seed.VehicleB : seed.VehicleA, OwnVehicleDamaged = true },
            ClaimNumber = "CLM-TEST-LINES",
            Policy = luxury ? seed.PolicyB : seed.PolicyA,
            Customer = luxury ? seed.CustomerB : seed.CustomerA,
            Department = seed.Department,
            AssignedEmployee = seed.Adjuster,
            IncidentType = IncidentType.CollisionWithVehicleOrObject,
            IncidentTypeLabel = "Collision",
            IncidentDescription = "Front-end collision",
            IncidentDate = new DateOnly(2026, 9, 1),
            IncidentTime = new TimeOnly(9, 0),
            IncidentLocation = "123 Test St",
            EstimatedLossAmount = 18500m,
            PoliceReportStatus = PoliceReportStatus.Available,
            Status = status,
            Severity = ClaimSeverity.High,
            VerificationCompletedAt = verified ? DateTime.UtcNow : null,
        };
        var collision = new ClaimCoverage { Claim = claim, PolicyCoverage = luxury ? seed.PolicyBCollision : seed.PolicyACollision };
        context.Claims.Add(claim);
        context.ClaimCoverages.Add(collision);
        context.SaveChanges();
        return (seed, claim, collision);
    }

    private static ClaimsController Adjuster(ApplicationDbContext context, TestSeed seed) =>
        TestClaimsController.Build(context, TestPrincipal.ForEmployee(seed.Adjuster.Id, "Adjuster"));

    private static EvaluationLineRequest Line(
        string description,
        RepairCategory? category,
        decimal estimate,
        EvaluationLineStatus status = EvaluationLineStatus.Supported,
        decimal? supported = null,
        string? reason = null,
        string? overrideReason = null,
        int? sourceDocumentId = null,
        int? claimCoverageId = null) =>
        new(claimCoverageId, description, category, estimate, status, supported, reason, overrideReason, sourceDocumentId);

    private static ClaimEvaluationResult Ok(IActionResult result) =>
        Assert.IsType<ClaimEvaluationResult>(Assert.IsType<OkObjectResult>(result).Value);

    private static string BadRequest(IActionResult result) =>
        Assert.IsType<string>(Assert.IsType<BadRequestObjectResult>(result).Value);

    [Fact]
    public async Task BmwX5Example_SuggestionsCapAtBenchmark_AndPayableIsComputedServerSide()
    {
        using var context = TestDb.Create();
        var (seed, claim, _) = Setup(context, luxury: true);
        var controller = Adjuster(context, seed);

        ClaimEvaluationResult result = null!;
        foreach (var line in new[]
                 {
                     Line("Front bumper / exterior repair", RepairCategory.BodyExterior, 4500m),
                     Line("Windshield / glass", RepairCategory.Glass, 5400m),
                     Line("Headlamp", RepairCategory.Lighting, 3000m),
                     Line("Paint / refinish", RepairCategory.PaintRefinish, 2500m),
                     Line("Calibration / electronics", RepairCategory.CalibrationElectronics, 2800m),
                 })
        {
            result = Ok(await controller.AddEvaluationLine(claim.Id, line));
        }

        Assert.Equal(VehicleClass.Luxury, result.VehicleClass);
        Assert.Equal(75000m, result.VehicleValue);
        var evaluation = Assert.Single(result.Evaluations);
        Assert.Equal(1, evaluation.Version);
        Assert.Equal(EvaluationStatus.Draft, evaluation.Status);
        Assert.Equal(18200m, evaluation.EstimateTotal);
        Assert.Equal(17500m, evaluation.SupportedLossAmount);
        Assert.Equal(16500m, evaluation.AfterDeductible);
        Assert.Equal(16500m, evaluation.PayableAmount);
        Assert.False(evaluation.LimitApplied);

        var glass = evaluation.Lines.Single(l => l.RepairCategory == RepairCategory.Glass);
        Assert.Equal(5000m, glass.BenchmarkAmount);
        Assert.Equal(5000m, glass.SystemSuggestedAmount);
        Assert.Equal(5000m, glass.SupportedAmount);
        Assert.All(evaluation.Lines, l => Assert.False(l.IsOverride));

        Assert.Single(context.ActivityLogs, a => a.Action == ActivityAction.EvaluationCreated);
        Assert.Equal(5, context.ActivityLogs.Count(a => a.Action == ActivityAction.EvaluationLineReviewed));
    }

    [Fact]
    public async Task BenchmarkCheck_IsComputedPerLine_WithASummary()
    {
        using var context = TestDb.Create();
        var (seed, claim, _) = Setup(context, luxury: true);
        var controller = Adjuster(context, seed);
        Ok(await controller.AddEvaluationLine(claim.Id, Line("Bumper", RepairCategory.BodyExterior, 4500m)));       // within $5,000
        Ok(await controller.AddEvaluationLine(claim.Id, Line("Windshield", RepairCategory.Glass, 5400m)));          // over by $400
        Ok(await controller.AddEvaluationLine(claim.Id, Line("Calibration", RepairCategory.CalibrationElectronics, 2800m))); // over by $300
        Ok(await controller.AddEvaluationLine(claim.Id, Line("Headlamp", RepairCategory.Lighting, 3500m)));         // exactly the benchmark
        var result = Ok(await controller.AddEvaluationLine(claim.Id,
            Line("Trailer hitch", null, 300m, supported: 300m, overrideReason: "Damaged in the impact.")));

        var evaluation = Assert.Single(result.Evaluations);
        BenchmarkCheck Check(string d) => evaluation.Lines.Single(l => l.Description == d).BenchmarkCheck;
        Assert.Equal(BenchmarkCheck.Within, Check("Bumper"));
        Assert.Equal(BenchmarkCheck.Over, Check("Windshield"));
        Assert.Equal(400m, evaluation.Lines.Single(l => l.Description == "Windshield").OverBenchmarkBy);
        Assert.Equal(BenchmarkCheck.Within, Check("Headlamp"));
        Assert.Equal(BenchmarkCheck.NoBenchmark, Check("Trailer hitch"));
        Assert.Null(evaluation.Lines.Single(l => l.Description == "Bumper").OverBenchmarkBy);
        Assert.Equal(2, evaluation.LinesOverBenchmark);
        Assert.Equal(700m, evaluation.CappedByBenchmark);
    }

    [Fact]
    public async Task Benchmark_UsesTheClaimVehicleClass_AndNeverRaisesALowerEstimate()
    {
        using var context = TestDb.Create();
        var (seed, claim, _) = Setup(context); // Standard class

        var result = Ok(await Adjuster(context, seed).AddEvaluationLine(claim.Id, Line("Side window", RepairCategory.Glass, 1200m)));

        var line = Assert.Single(Assert.Single(result.Evaluations).Lines);
        Assert.Equal(1500m, line.BenchmarkAmount);
        Assert.Equal(1200m, line.SystemSuggestedAmount);
        Assert.Equal(1200m, line.SupportedAmount);
    }

    [Fact]
    public async Task AboveBenchmarkOverride_RequiresReason_AndIsAudited()
    {
        using var context = TestDb.Create();
        var (seed, claim, _) = Setup(context, luxury: true);
        var controller = Adjuster(context, seed);

        BadRequest(await controller.AddEvaluationLine(claim.Id, Line("Windshield", RepairCategory.Glass, 5400m, supported: 5250m)));
        Assert.Empty(context.EvaluationLineItems);

        var result = Ok(await controller.AddEvaluationLine(claim.Id,
            Line("Windshield", RepairCategory.Glass, 5400m, supported: 5250m, overrideReason: "Additional documented OEM repair requirement.")));

        var line = Assert.Single(Assert.Single(result.Evaluations).Lines);
        Assert.True(line.IsOverride);
        Assert.Equal(5000m, line.SystemSuggestedAmount);
        Assert.Equal(5250m, line.SupportedAmount);
        Assert.Equal("Additional documented OEM repair requirement.", line.OverrideReason);
        var audit = Assert.Single(context.ActivityLogs, a => a.Action == ActivityAction.EvaluationOverrideRecorded);
        Assert.Equal("Additional documented OEM repair requirement.", audit.Reason);
    }

    [Fact]
    public async Task SupportedAmount_CannotExceedTheEstimate_OrBeNegative()
    {
        using var context = TestDb.Create();
        var (seed, claim, _) = Setup(context, luxury: true);
        var controller = Adjuster(context, seed);

        BadRequest(await controller.AddEvaluationLine(claim.Id,
            Line("Windshield", RepairCategory.Glass, 5400m, supported: 5500m, overrideReason: "More")));
        BadRequest(await controller.AddEvaluationLine(claim.Id,
            Line("Windshield", RepairCategory.Glass, 5400m, EvaluationLineStatus.Reduced, supported: -1m, reason: "x")));
        Assert.Empty(context.EvaluationLineItems);
    }

    [Fact]
    public async Task Reduced_RequiresReason_AndMustBeBelowTheSuggestion()
    {
        using var context = TestDb.Create();
        var (seed, claim, _) = Setup(context, luxury: true);
        var controller = Adjuster(context, seed);

        // Supporting less than the suggestion must be marked Reduced, not Supported.
        BadRequest(await controller.AddEvaluationLine(claim.Id, Line("Paint", RepairCategory.PaintRefinish, 2500m, supported: 2200m)));
        BadRequest(await controller.AddEvaluationLine(claim.Id,
            Line("Paint", RepairCategory.PaintRefinish, 2500m, EvaluationLineStatus.Reduced, supported: 2200m)));
        BadRequest(await controller.AddEvaluationLine(claim.Id,
            Line("Paint", RepairCategory.PaintRefinish, 2500m, EvaluationLineStatus.Reduced, supported: 2500m, reason: "Not reduced")));
        Assert.Empty(context.EvaluationLineItems);

        var result = Ok(await controller.AddEvaluationLine(claim.Id,
            Line("Paint", RepairCategory.PaintRefinish, 2500m, EvaluationLineStatus.Reduced, supported: 2200m,
                reason: "Duplicate refinishing charge removed after document review.")));

        var evaluation = Assert.Single(result.Evaluations);
        var line = Assert.Single(evaluation.Lines);
        Assert.Equal(EvaluationLineStatus.Reduced, line.Status);
        Assert.Equal(2200m, line.SupportedAmount);
        Assert.True(line.IsOverride);
        Assert.Null(line.OverrideReason);
        Assert.Equal(2200m, evaluation.SupportedLossAmount);
        Assert.Equal(1200m, evaluation.PayableAmount);
    }

    [Fact]
    public async Task Reduced_AtTheBenchmarkCap_PointsTheAdjusterToSupported()
    {
        using var context = TestDb.Create();
        var (seed, claim, _) = Setup(context, luxury: true);
        var controller = Adjuster(context, seed);

        // $2,800 calibration on a Luxury vehicle is already capped at the $2,500 benchmark.
        var error = BadRequest(await controller.AddEvaluationLine(claim.Id,
            Line("Calibration", RepairCategory.CalibrationElectronics, 2800m, EvaluationLineStatus.Reduced, 2500m, "Capped")));
        Assert.Contains("already caps this line", error);

        var result = Ok(await controller.AddEvaluationLine(claim.Id, Line("Calibration", RepairCategory.CalibrationElectronics, 2800m)));
        Assert.Equal(2500m, Assert.Single(Assert.Single(result.Evaluations).Lines).SupportedAmount);
    }

    [Fact]
    public async Task Unsupported_RequiresReason_AndIsAlwaysZero()
    {
        using var context = TestDb.Create();
        var (seed, claim, _) = Setup(context);
        var controller = Adjuster(context, seed);

        BadRequest(await controller.AddEvaluationLine(claim.Id, Line("Oil change", null, 120m, EvaluationLineStatus.Unsupported)));
        BadRequest(await controller.AddEvaluationLine(claim.Id,
            Line("Oil change", null, 120m, EvaluationLineStatus.Unsupported, supported: 50m, reason: "Maintenance")));

        var result = Ok(await controller.AddEvaluationLine(claim.Id,
            Line("Oil change", null, 120m, EvaluationLineStatus.Unsupported, reason: "Routine maintenance unrelated to the reported collision.")));

        var evaluation = Assert.Single(result.Evaluations);
        var line = Assert.Single(evaluation.Lines);
        Assert.Equal(0m, line.SupportedAmount);
        Assert.False(line.IsOverride);
        Assert.Equal(120m, evaluation.EstimateTotal);
        Assert.Equal(0m, evaluation.SupportedLossAmount);
        Assert.Equal(0m, evaluation.PayableAmount);
    }

    [Fact]
    public async Task ItemWithNoBenchmark_CannotBeSilentlySupported()
    {
        using var context = TestDb.Create();
        var (seed, claim, _) = Setup(context);
        var controller = Adjuster(context, seed);

        // Uncategorised item: no benchmark, no suggestion.
        BadRequest(await controller.AddEvaluationLine(claim.Id, Line("Trailer hitch", null, 400m)));
        BadRequest(await controller.AddEvaluationLine(claim.Id, Line("Trailer hitch", null, 400m, supported: 400m)));

        // A category whose benchmark row is missing is treated the same way.
        context.RepairBenchmarks.Remove(context.RepairBenchmarks.Single(b =>
            b.VehicleClass == VehicleClass.Standard && b.RepairCategory == RepairCategory.Lighting));
        context.SaveChanges();
        BadRequest(await controller.AddEvaluationLine(claim.Id, Line("Headlamp", RepairCategory.Lighting, 900m)));
        Assert.Empty(context.EvaluationLineItems);

        var result = Ok(await controller.AddEvaluationLine(claim.Id,
            Line("Trailer hitch", null, 400m, supported: 400m, overrideReason: "Hitch damaged in the rear impact; shown in photos.")));

        var line = Assert.Single(Assert.Single(result.Evaluations).Lines);
        Assert.Null(line.BenchmarkAmount);
        Assert.Null(line.SystemSuggestedAmount);
        Assert.True(line.IsOverride);
        Assert.Single(context.ActivityLogs, a => a.Action == ActivityAction.EvaluationOverrideRecorded);
    }

    [Fact]
    public async Task NeedsReview_HasNoSupportedAmount_AndIsCounted()
    {
        using var context = TestDb.Create();
        var (seed, claim, _) = Setup(context);

        var result = Ok(await Adjuster(context, seed).AddEvaluationLine(claim.Id,
            Line("Rear sensor", RepairCategory.CalibrationElectronics, 800m, EvaluationLineStatus.NeedsReview, supported: 800m)));

        var evaluation = Assert.Single(result.Evaluations);
        Assert.Null(Assert.Single(evaluation.Lines).SupportedAmount);
        Assert.Equal(1, evaluation.NeedsReviewCount);
        Assert.Equal(0m, evaluation.SupportedLossAmount);
    }

    [Fact]
    public async Task InvalidLineInput_IsRejected()
    {
        using var context = TestDb.Create();
        var (seed, claim, _) = Setup(context);
        var controller = Adjuster(context, seed);

        BadRequest(await controller.AddEvaluationLine(claim.Id, Line("  ", RepairCategory.Glass, 500m)));
        BadRequest(await controller.AddEvaluationLine(claim.Id, Line("Glass", RepairCategory.Glass, 0m)));
        BadRequest(await controller.AddEvaluationLine(claim.Id, Line("Glass", RepairCategory.Glass, -10m)));
        BadRequest(await controller.AddEvaluationLine(claim.Id, Line("Glass", RepairCategory.Glass, 500m, sourceDocumentId: 9999)));

        // Roadside & Mobility is not evaluated by the repair engine.
        var roadside = new ClaimCoverage { ClaimId = claim.Id, PolicyCoverageId = seed.PolicyARoadside.Id };
        context.ClaimCoverages.Add(roadside);
        context.SaveChanges();
        BadRequest(await controller.AddEvaluationLine(claim.Id, Line("Tow", null, 150m, claimCoverageId: roadside.Id)));

        Assert.Empty(context.EvaluationLineItems);
        Assert.Empty(context.ClaimEvaluations);
    }

    [Fact]
    public async Task SourceDocument_OnTheClaim_IsRecorded()
    {
        using var context = TestDb.Create();
        var (seed, claim, _) = Setup(context);
        var estimate = new ClaimDocument
        {
            ClaimId = claim.Id, DocumentType = ClaimDocumentType.RepairEstimate, FileName = "estimate.pdf", StoragePath = "x",
        };
        context.ClaimDocuments.Add(estimate);
        context.SaveChanges();

        var result = Ok(await Adjuster(context, seed).AddEvaluationLine(claim.Id,
            Line("Bumper", RepairCategory.BodyExterior, 1800m, sourceDocumentId: estimate.Id)));

        Assert.Equal(estimate.Id, Assert.Single(Assert.Single(result.Evaluations).Lines).SourceClaimDocumentId);
    }

    [Fact]
    public async Task UpdateAndDelete_ReSnapshotTheBenchmark_AndRecalculate()
    {
        using var context = TestDb.Create();
        var (seed, claim, _) = Setup(context, luxury: true);
        var controller = Adjuster(context, seed);

        Ok(await controller.AddEvaluationLine(claim.Id, Line("Bumper", RepairCategory.BodyExterior, 4500m)));
        var added = Ok(await controller.AddEvaluationLine(claim.Id, Line("Lamp", RepairCategory.Lighting, 4000m)));
        var lampId = added.Evaluations[0].Lines.Single(l => l.Description == "Lamp").Id;
        Assert.Equal(8000m, added.Evaluations[0].SupportedLossAmount); // 4,500 + min(4,000, 3,500)

        // Re-categorised as glass: benchmark $5,000, so the full $4,000 is suggested.
        var updated = Ok(await controller.UpdateEvaluationLine(claim.Id, lampId, Line("Glass panel", RepairCategory.Glass, 4000m)));
        var line = updated.Evaluations[0].Lines.Single(l => l.Id == lampId);
        Assert.Equal(5000m, line.BenchmarkAmount);
        Assert.Equal(4000m, line.SupportedAmount);
        Assert.Equal(8500m, updated.Evaluations[0].SupportedLossAmount);

        var deleted = Ok(await controller.DeleteEvaluationLine(claim.Id, lampId));
        Assert.Single(deleted.Evaluations[0].Lines);
        Assert.Equal(4500m, deleted.Evaluations[0].SupportedLossAmount);
        Assert.Equal(3500m, deleted.Evaluations[0].PayableAmount);

        Assert.IsType<NotFoundObjectResult>(await controller.DeleteEvaluationLine(claim.Id, lampId));
        Assert.Equal(4, context.ActivityLogs.Count(a => a.Action == ActivityAction.EvaluationLineReviewed));
    }

    [Fact]
    public async Task LineFromAnotherClaim_IsNotFound()
    {
        using var context = TestDb.Create();
        var (seed, claim, _) = Setup(context);
        var controller = Adjuster(context, seed);
        var lineId = Ok(await controller.AddEvaluationLine(claim.Id, Line("Bumper", RepairCategory.BodyExterior, 900m)))
            .Evaluations[0].Lines[0].Id;

        var other = new Claim
        {
            Auto = new AutoClaimDetails { VehicleId = claim.Auto!.VehicleId },
            ClaimNumber = "CLM-TEST-OTHER", PolicyId = claim.PolicyId, CustomerId = claim.CustomerId,
            DepartmentId = claim.DepartmentId, AssignedEmployeeId = seed.Adjuster.Id, IncidentTypeLabel = "Collision",
            IncidentDescription = "x", IncidentLocation = "x", EstimatedLossAmount = 100m, Status = ClaimStatus.UnderReview,
            VerificationCompletedAt = DateTime.UtcNow,
        };
        context.Claims.Add(other);
        context.SaveChanges();

        Assert.IsType<NotFoundObjectResult>(await controller.UpdateEvaluationLine(other.Id, lineId, Line("Bumper", RepairCategory.BodyExterior, 900m)));
        Assert.IsType<NotFoundObjectResult>(await controller.DeleteEvaluationLine(other.Id, lineId));
    }

    [Fact]
    public async Task Lines_AreRejected_BeforeVerification_OrWhenNotUnderReview()
    {
        using var unverifiedContext = TestDb.Create();
        var unverified = Setup(unverifiedContext, verified: false);
        BadRequest(await Adjuster(unverifiedContext, unverified.Seed).AddEvaluationLine(unverified.Claim.Id, Line("Bumper", RepairCategory.BodyExterior, 900m)));

        using var pausedContext = TestDb.Create();
        var paused = Setup(pausedContext, status: ClaimStatus.MoreInfoRequired);
        BadRequest(await Adjuster(pausedContext, paused.Seed).AddEvaluationLine(paused.Claim.Id, Line("Bumper", RepairCategory.BodyExterior, 900m)));

        Assert.Empty(unverifiedContext.ClaimEvaluations);
        Assert.Empty(pausedContext.ClaimEvaluations);
    }

    [Fact]
    public async Task Lines_AreForbidden_ForUnassignedAdjusterAndCustomer()
    {
        using var context = TestDb.Create();
        var (seed, claim, _) = Setup(context);

        var other = TestClaimsController.Build(context, TestPrincipal.ForEmployee(999, "Adjuster"));
        Assert.Equal(StatusCodes.Status403Forbidden,
            Assert.IsType<ObjectResult>(await other.AddEvaluationLine(claim.Id, Line("Bumper", RepairCategory.BodyExterior, 900m))).StatusCode);

        var customer = TestClaimsController.Build(context, TestPrincipal.ForCustomer(seed.CustomerA.Id));
        Assert.Equal(StatusCodes.Status403Forbidden,
            Assert.IsType<ObjectResult>(await customer.AddEvaluationLine(claim.Id, Line("Bumper", RepairCategory.BodyExterior, 900m))).StatusCode);

        Assert.Empty(context.ClaimEvaluations);
    }
}
