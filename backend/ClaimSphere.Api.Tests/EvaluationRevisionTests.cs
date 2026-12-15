using ClaimSphere.Api.Controllers;
using ClaimSphere.Api.Data;
using ClaimSphere.Api.Models;
using ClaimSphere.Api.Services;
using ClaimSphere.Api.Tests.Helpers;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Xunit;

namespace ClaimSphere.Api.Tests;

// New evidence, out-of-date evaluations and revisions (Evaluation design §19–§20). The adjuster
// decides when new evidence matters; an out-of-date version cannot support a Decision; a
// revision copies the lines into the next version and nothing is ever deleted.
public class EvaluationRevisionTests
{
    private static (TestSeed Seed, Claim Claim, ClaimCoverage Collision, ClaimsController Controller) Setup(ApplicationDbContext context)
    {
        var seed = TestSeed.Build(context);
        var claim = new Claim
        {
            Auto = new AutoClaimDetails { Vehicle = seed.VehicleA, OwnVehicleDamaged = true },
            ClaimNumber = "CLM-TEST-REV",
            Policy = seed.PolicyA, // Standard
            Customer = seed.CustomerA,
            Department = seed.Department,
            AssignedEmployee = seed.Adjuster,
            IncidentType = IncidentType.CollisionWithVehicleOrObject,
            IncidentTypeLabel = "Collision",
            IncidentDescription = "Front-end collision",
            IncidentDate = new DateOnly(2026, 9, 1),
            IncidentTime = new TimeOnly(9, 0),
            IncidentLocation = "123 Test St",
            EstimatedLossAmount = 3000m,
            PoliceReportStatus = PoliceReportStatus.Available,
            Status = ClaimStatus.UnderReview,
            Severity = ClaimSeverity.Medium,
            VerificationCompletedAt = DateTime.UtcNow,
        };
        var collision = new ClaimCoverage { Claim = claim, PolicyCoverage = seed.PolicyACollision }; // $500 deductible
        context.Claims.Add(claim);
        context.ClaimCoverages.Add(collision);
        context.SaveChanges();
        return (seed, claim, collision, TestClaimsController.Build(context, TestPrincipal.ForEmployee(seed.Adjuster.Id, "Adjuster")));
    }

    private static EvaluationLineRequest Line(string description, RepairCategory category, decimal estimate) =>
        new(null, description, category, estimate, EvaluationLineStatus.Supported, null, null, null, null);

    // Two lines: bumper $1,200 + windshield $1,400 = $2,600 supported, $2,100 payable.
    private static async Task FinalizeFirstVersion(ApplicationDbContext context, ClaimsController controller, Claim claim)
    {
        TestEvaluation.AddRepairEstimate(context, claim.Id);
        Assert.IsType<OkObjectResult>(await controller.AddEvaluationLine(claim.Id, Line("Bumper", RepairCategory.BodyExterior, 1200m)));
        Assert.IsType<OkObjectResult>(await controller.AddEvaluationLine(claim.Id, Line("Windshield", RepairCategory.Glass, 1400m)));
        Assert.IsType<OkObjectResult>(await controller.FinalizeEvaluation(claim.Id, new FinalizeEvaluationRequest(null)));
    }

    private static ClaimEvaluationResult Ok(IActionResult result) =>
        Assert.IsType<ClaimEvaluationResult>(Assert.IsType<OkObjectResult>(result).Value);

    private static string Error(IActionResult result) => (string)Assert.IsType<BadRequestObjectResult>(result).Value!;

    private static ApproveClaimRequest Approve() => new(DecisionType.Full, "Your claim is approved.", "Supported per estimate.");

    [Fact]
    public async Task NewEvidence_AfterFinalize_IsOnlyAWarning()
    {
        using var context = TestDb.Create();
        var (_, claim, _, controller) = Setup(context);
        await FinalizeFirstVersion(context, controller, claim);

        var supplement = new ClaimDocument
        {
            ClaimId = claim.Id, DocumentType = ClaimDocumentType.RepairEstimate, FileName = "supplement.pdf", StoragePath = "x",
            ReviewStatus = DocumentReviewStatus.Reviewed, UploadedAt = DateTime.UtcNow.AddSeconds(5),
        };
        context.ClaimDocuments.Add(supplement);
        context.SaveChanges();

        var result = Ok(await controller.GetEvaluation(claim.Id));
        var warning = Assert.Single(result.NewEvidenceSinceFinalized);
        Assert.Equal("supplement.pdf", warning.FileName);
        Assert.Equal(EvaluationStatus.Finalized, Assert.Single(result.Evaluations).Status);
        Assert.NotNull((await context.Claims.FindAsync(claim.Id))!.EvaluationCompletedAt);
    }

    [Fact]
    public async Task MarkStale_RequiresAReason_AndAFinalizedEvaluation()
    {
        using var context = TestDb.Create();
        var (_, claim, _, controller) = Setup(context);
        TestEvaluation.AddRepairEstimate(context, claim.Id);
        Assert.IsType<OkObjectResult>(await controller.AddEvaluationLine(claim.Id, Line("Bumper", RepairCategory.BodyExterior, 1200m)));

        Assert.Contains("Only a finalized", Error(await controller.MarkEvaluationStale(claim.Id, new MarkEvaluationStaleRequest("Supplement"))));

        Assert.IsType<OkObjectResult>(await controller.FinalizeEvaluation(claim.Id, new FinalizeEvaluationRequest(null)));
        Assert.Contains("reason", Error(await controller.MarkEvaluationStale(claim.Id, new MarkEvaluationStaleRequest("  "))));
        Assert.Equal(EvaluationStatus.Finalized, context.ClaimEvaluations.Single().Status);
    }

    [Fact]
    public async Task MarkStale_BlocksDecisionAndEditing_AndClearsTheClaimTotals()
    {
        using var context = TestDb.Create();
        var (_, claim, collision, controller) = Setup(context);
        await FinalizeFirstVersion(context, controller, claim);

        var result = Ok(await controller.MarkEvaluationStale(claim.Id,
            new MarkEvaluationStaleRequest("Shop sent a supplement for hidden damage.")));

        var evaluation = Assert.Single(result.Evaluations);
        Assert.Equal(EvaluationStatus.Stale, evaluation.Status);
        Assert.Equal("Shop sent a supplement for hidden damage.", evaluation.StaleReason);
        Assert.Equal(2100m, evaluation.PayableAmount); // the version keeps its own totals for history
        Assert.Null(result.DerivedDecisionType);

        var saved = (await context.Claims.FindAsync(claim.Id))!;
        Assert.Null(saved.EvaluationCompletedAt);
        Assert.Null(saved.PayableAmount);
        Assert.Null((await context.ClaimCoverages.FindAsync(collision.Id))!.PayableAmount);

        Assert.Contains("finalize the evaluation", Error(await controller.Approve(claim.Id, Approve())));
        Assert.Contains("start a revision", Error(await controller.AddEvaluationLine(claim.Id, Line("Lamp", RepairCategory.Lighting, 300m))));
        Assert.Contains("start a revision", Error(await controller.FinalizeEvaluation(claim.Id, new FinalizeEvaluationRequest(null))));
        var audit = Assert.Single(context.ActivityLogs, a => a.Action == ActivityAction.EvaluationMarkedStale);
        Assert.Equal("Shop sent a supplement for hidden damage.", audit.Reason);
    }

    [Fact]
    public async Task Revise_RequiresAnOutOfDateEvaluation()
    {
        using var context = TestDb.Create();
        var (_, claim, _, controller) = Setup(context);
        await FinalizeFirstVersion(context, controller, claim);

        Assert.Contains("out of date", Error(await controller.ReviseEvaluation(claim.Id)));
        Assert.Single(context.ClaimEvaluations);
    }

    [Fact]
    public async Task Revise_CopiesLinesIntoANewDraft_AndKeepsTheOldVersion()
    {
        using var context = TestDb.Create();
        var (_, claim, _, controller) = Setup(context);
        await FinalizeFirstVersion(context, controller, claim);
        Ok(await controller.MarkEvaluationStale(claim.Id, new MarkEvaluationStaleRequest("Supplement received.")));

        var result = Ok(await controller.ReviseEvaluation(claim.Id));

        var current = Assert.Single(result.Evaluations);
        Assert.Equal(2, current.Version);
        Assert.Equal(EvaluationStatus.Draft, current.Status);
        Assert.Equal(2, current.Lines.Count);
        Assert.Equal(2600m, current.SupportedLossAmount);

        Assert.Equal(2, result.Versions.Count);
        var v1 = result.Versions.Single(v => v.Version == 1);
        Assert.Equal(EvaluationStatus.Superseded, v1.Status);
        Assert.Equal("Supplement received.", v1.StaleReason);
        Assert.Equal(4, context.EvaluationLineItems.Count()); // v1's lines are untouched
        Assert.Single(context.ActivityLogs, a => a.Action == ActivityAction.EvaluationRevised);
        Assert.True(result.CanEdit);
    }

    [Fact]
    public async Task RevisedLines_ReplaceTheOldOnes_AndTheNewVersionSupportsTheDecision()
    {
        using var context = TestDb.Create();
        var (_, claim, _, controller) = Setup(context);
        await FinalizeFirstVersion(context, controller, claim);
        Ok(await controller.MarkEvaluationStale(claim.Id, new MarkEvaluationStaleRequest("Revised glass estimate.")));
        var revision = Ok(await controller.ReviseEvaluation(claim.Id));

        // The supplement revises the windshield line rather than adding a second one.
        var glassId = revision.Evaluations[0].Lines.Single(l => l.RepairCategory == RepairCategory.Glass).Id;
        Assert.IsType<OkObjectResult>(await controller.UpdateEvaluationLine(claim.Id, glassId, Line("Windshield (revised)", RepairCategory.Glass, 1500m)));
        var finalized = Ok(await controller.FinalizeEvaluation(claim.Id, new FinalizeEvaluationRequest(null)));

        Assert.Equal(2700m, finalized.Evaluations[0].SupportedLossAmount); // 1,200 + 1,500, not 1,200 + 1,400 + 1,500
        Assert.Equal(2200m, finalized.TotalPayable);
        Assert.IsType<OkObjectResult>(await controller.Approve(claim.Id, Approve()));
        Assert.Equal(2200m, (await context.Claims.FindAsync(claim.Id))!.PayableAmount);

        // The superseded version is still readable with its original lines.
        var v1Id = finalized.Versions.Single(v => v.Version == 1).Id;
        var v1 = Assert.IsType<CoverageEvaluationDto>(Assert.IsType<OkObjectResult>(await controller.GetEvaluationVersion(claim.Id, v1Id)).Value);
        Assert.Equal(EvaluationStatus.Superseded, v1.Status);
        Assert.Contains(v1.Lines, l => l.Description == "Windshield" && l.SupportedAmount == 1400m);
        Assert.Equal(2600m, v1.SupportedLossAmount);
    }

    [Fact]
    public async Task MarkStale_IsNotAllowed_AfterTheDecision()
    {
        using var context = TestDb.Create();
        var (_, claim, _, controller) = Setup(context);
        await FinalizeFirstVersion(context, controller, claim);
        Assert.IsType<OkObjectResult>(await controller.Approve(claim.Id, Approve()));

        Assert.Contains("Under Review", Error(await controller.MarkEvaluationStale(claim.Id, new MarkEvaluationStaleRequest("Late supplement"))));
    }

    [Fact]
    public async Task VersionsAndRevisionActions_AreScopedToTheClaimAndTheAssignedAdjuster()
    {
        using var context = TestDb.Create();
        var (seed, claim, _, controller) = Setup(context);
        await FinalizeFirstVersion(context, controller, claim);
        var evaluationId = context.ClaimEvaluations.Single().Id;

        Assert.IsType<NotFoundResult>(await controller.GetEvaluationVersion(claim.Id, evaluationId + 100));

        var other = TestClaimsController.Build(context, TestPrincipal.ForEmployee(999, "Adjuster"));
        Assert.Equal(StatusCodes.Status403Forbidden,
            Assert.IsType<ObjectResult>(await other.MarkEvaluationStale(claim.Id, new MarkEvaluationStaleRequest("x"))).StatusCode);
        Assert.Equal(StatusCodes.Status403Forbidden, Assert.IsType<ObjectResult>(await other.ReviseEvaluation(claim.Id)).StatusCode);
        Assert.Equal(StatusCodes.Status403Forbidden,
            Assert.IsType<ObjectResult>(await other.GetEvaluationVersion(claim.Id, evaluationId)).StatusCode);

        var customer = TestClaimsController.Build(context, TestPrincipal.ForCustomer(seed.CustomerA.Id));
        Assert.Equal(StatusCodes.Status403Forbidden,
            Assert.IsType<ObjectResult>(await customer.GetEvaluationVersion(claim.Id, evaluationId)).StatusCode);
        Assert.Equal(EvaluationStatus.Finalized, context.ClaimEvaluations.Single().Status);
    }
}
