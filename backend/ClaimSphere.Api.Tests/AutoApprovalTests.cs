using System.Text.Json;
using ClaimSphere.Api.Data;
using ClaimSphere.Api.Models;
using ClaimSphere.Api.Services;
using ClaimSphere.Api.Services.Ai;
using ClaimSphere.Api.Tests.Helpers;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;
using Claim = ClaimSphere.Api.Models.Claim;

namespace ClaimSphere.Api.Tests;

// B3: a New claim that passes every check (low severity, low risk, consistent evidence, all
// documents fine, own car only, every line within benchmark) is approved by ClaimSphere on its
// own; otherwise the checks say why not and the adjuster decides.
public class AutoApprovalTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly DateOnly Day = new(2026, 9, 1);

    private static RepairEstimateExtraction Estimate(decimal body = 900m, decimal paint = 400m) =>
        new("Bayside Auto Body", "E-1", "2026-09-02", "Ann Test", null, null, "TESTVINA000000001", 2024, "Toyota", "Camry", body + paint,
            new List<ExtractedRepairLine>
            {
                new("Rear bumper cover repair", RepairCategory.BodyExterior, body),
                new("Refinish rear bumper", RepairCategory.PaintRefinish, paint),
            }, new List<string>(), "2026-09-01", "Collision", "Rear");

    private static (ApplicationDbContext Context, TestSeed Seed, Claim Claim, AutoApprovalService Service) Setup(
        RepairEstimateExtraction? estimate = null, ClaimStatus status = ClaimStatus.New, bool towing = false)
    {
        var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var claim = new Claim
        {
            Auto = new AutoClaimDetails { Vehicle = seed.VehicleA, OwnVehicleDamaged = true, NeededTowingOrRental = towing, DamagedArea = "Rear" },
            ClaimNumber = "CLM-AUTO", Policy = seed.PolicyA, Customer = seed.CustomerA, Department = seed.Department,
            AssignedEmployee = seed.Adjuster, IncidentType = IncidentType.CollisionWithVehicleOrObject, IncidentTypeLabel = "Collision",
            IncidentDescription = "Rear-ended at a red light.", IncidentDate = Day, IncidentTime = new TimeOnly(9, 0),
            IncidentLocation = "Route 1, Edison, NJ 08817", Status = status, Severity = ClaimSeverity.Low, EstimatedLossAmount = 1300m,
            CreatedAt = new DateTime(2026, 9, 2, 9, 0, 0, DateTimeKind.Utc), PoliceReportStatus = PoliceReportStatus.NotAvailable,
        };
        context.Claims.Add(claim);
        context.ClaimCoverages.Add(new ClaimCoverage { Claim = claim, PolicyCoverage = seed.PolicyACollision });   // $500 deductible
        context.SaveChanges();

        var document = new ClaimDocument
        {
            ClaimId = claim.Id, DocumentType = ClaimDocumentType.RepairEstimate, FileName = "estimate.pdf", StoragePath = "uploads/x/estimate.pdf",
            FileHash = "ESTIMATE", ReadStatus = DocumentAnalysisStatus.Completed, ReadCheck = DocumentReadCheck.Confirmed,
        };
        context.ClaimDocuments.Add(document);
        context.SaveChanges();
        context.DocumentAnalyses.Add(new DocumentAnalysis
        {
            ClaimDocumentId = document.Id, ClaimId = claim.Id, AnalysisType = DocumentAnalysisService.AnalysisType, Provider = LayoutReading.Provider,
            Status = DocumentAnalysisStatus.Completed, ExtractedJson = JsonSerializer.Serialize(estimate ?? Estimate(), Json),
        });
        context.SaveChanges();

        var http = new DefaultHttpContext { User = TestPrincipal.ForCustomer(seed.CustomerA.Id) };   // the customer's upload sets it off
        var logger = new ActivityLogger(context, new HttpContextAccessor { HttpContext = http });
        var storage = new LocalFileStorage(Path.Combine(Path.GetTempPath(), "claimsphere-auto-" + Guid.NewGuid()));
        var aiOptions = Options.Create(new AiOptions { DefaultProvider = "TestAi", UseLayoutRules = true });
        var evaluation = new ClaimEvaluationService(context, logger, new RepairBenchmarkService(context), Options.Create(new EvaluationOptions()));
        var analyses = new DocumentAnalysisService(context, storage, new AiProviderRegistry(aiOptions), new FakeAiTextService(), logger, evaluation,
            aiOptions, NullLogger<DocumentAnalysisService>.Instance);
        var evidence = new EvidenceCheckService(context, logger);
        var risk = new RiskSignalService(context, storage);
        var assignment = new AssignmentService(context);
        var service = new AutoApprovalService(context, new DocumentAutoReview(context, evidence, risk),
            new RiskLevelService(context, evidence, risk, assignment, logger), evidence,
            new ClaimVerificationService(context, new ClaimEligibilityService(context)), evaluation, analyses,
            new RepairBenchmarkService(context), assignment, logger);
        return (context, seed, claim, service);
    }

    [Fact]
    public async Task A_clean_small_claim_is_approved_automatically_by_the_rules()
    {
        var (context, _, claim, service) = Setup();

        var checks = await service.TryApproveAsync(claim.Id);

        Assert.All(checks!, c => Assert.True(c.Passed, $"{c.Name}: {c.Detail}"));
        var saved = context.Claims.Single(c => c.Id == claim.Id);
        Assert.Equal(ClaimStatus.Approved, saved.Status);
        Assert.Equal(DecisionType.Full, saved.DecisionType);
        Assert.Equal(800m, saved.PayableAmount);   // $1,300 within benchmark, less the $500 deductible
        Assert.NotNull(saved.AutoApprovedAt);
        Assert.NotNull(saved.VerificationCompletedAt);
        Assert.Contains("Calculated payable: $800.00", saved.DecisionReason);

        // Recorded as ClaimSphere, not as the customer whose upload set it off.
        var approved = context.ActivityLogs.Single(a => a.Action == ActivityAction.ApprovedAutomatically);
        Assert.Equal(AutoApprovalService.SystemName, approved.ActorDisplayName);
        Assert.All(context.ActivityLogs.Where(a => a.Action == ActivityAction.EvaluationFinalized), a => Assert.Equal("System", a.ActorRole));
        var system = context.Employees.Single(e => e.IsSystem);
        Assert.False(system.IsActive);
        Assert.Equal(system.Id, context.ClaimEvaluations.Single().FinalizedByEmployeeId);
    }

    [Fact]
    public async Task Automatic_approval_sets_the_reserve_to_the_payable()
    {
        var (context, _, claim, service) = Setup();

        await service.TryApproveAsync(claim.Id);

        var row = Assert.Single(context.ClaimTransactions.Where(t => t.ClaimId == claim.Id));
        Assert.Equal((Models.TransactionType.ReserveSet, 800m, "Evaluation finalized"), (row.TransactionType, row.Amount, row.Reason));
        Assert.Equal(context.Employees.Single(e => e.IsSystem).Id, row.CreatedByEmployeeId);
        Assert.Contains(context.ClaimStatusHistory, h => h.ClaimId == claim.Id && h.ToStatus == ClaimStatus.Approved);
    }

    [Fact]
    public async Task A_line_over_the_benchmark_says_why_not_and_leaves_the_claim_to_the_adjuster()
    {
        var (context, _, claim, service) = Setup(Estimate(paint: 1640m));   // refinish benchmark is $1,500

        var checks = await service.TryApproveAsync(claim.Id);

        var lines = checks!.Single(c => c.Name == AutoApprovalService.CheckLines);
        Assert.False(lines.Passed);
        Assert.Equal("“Refinish rear bumper” is $140 over the benchmark ($1,640 vs $1,500)", lines.Detail);
        var saved = context.Claims.Single(c => c.Id == claim.Id);
        Assert.Equal(ClaimStatus.New, saved.Status);
        Assert.Null(saved.AutoApprovedAt);
        Assert.Contains("over the benchmark", saved.AutoApprovalChecksJson);   // kept for the Decision tab
    }

    [Fact]
    public async Task Towing_or_someone_elses_property_needs_an_adjuster()
    {
        var (context, _, claim, service) = Setup(towing: true);

        var checks = await service.TryApproveAsync(claim.Id);

        Assert.False(checks!.Single(c => c.Name == AutoApprovalService.CheckCoverage).Passed);
        Assert.Equal(ClaimStatus.New, context.Claims.Single(c => c.Id == claim.Id).Status);
    }

    [Fact]
    public async Task A_claim_the_adjuster_is_reviewing_is_never_approved_automatically()
    {
        var (context, _, claim, service) = Setup(status: ClaimStatus.UnderReview);

        Assert.Null(await service.TryApproveAsync(claim.Id));
        Assert.Equal(ClaimStatus.UnderReview, context.Claims.Single(c => c.Id == claim.Id).Status);
    }
}
