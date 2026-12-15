using System.Text.Json;
using ClaimSphere.Api.Controllers;
using ClaimSphere.Api.Data;
using ClaimSphere.Api.Models;
using ClaimSphere.Api.Services;
using ClaimSphere.Api.Services.Ai;
using ClaimSphere.Api.Tests.Helpers;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Xunit;
using Claim = ClaimSphere.Api.Models.Claim;

namespace ClaimSphere.Api.Tests;

// B2b: risk signals and open evidence findings add up to a risk level with reasons; High risk
// routes a New claim to a senior adjuster; an investigation blocks approval; approving a
// High-risk claim needs a note.
public class RiskLevelTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static RiskSignal Signal(RiskStrength strength, string title = "Signal") =>
        new(title, RiskGroup.Documents, strength, title, "Reason");

    private static EvidenceFinding Finding(string? money = null) =>
        new("area", EvidenceCheck.TopicArea, "The estimate repairs the front", "Reason", new List<string>(), new List<int>()) { MoneyAtStake = money };

    [Fact]
    public void Points_add_up_to_a_level_with_the_reasons()
    {
        Assert.Equal((RiskLevel.Low, 0), Pick(RiskLevelService.Score(new(), new())));
        // Low signals are capped at 2 points: context never makes a claim Medium on its own.
        Assert.Equal((RiskLevel.Low, 2), Pick(RiskLevelService.Score(Enumerable.Range(0, 4).Select(_ => Signal(RiskStrength.Low)).ToList(), new())));
        Assert.Equal((RiskLevel.Medium, 3), Pick(RiskLevelService.Score(new() { Signal(RiskStrength.High) }, new())));
        Assert.Equal((RiskLevel.High, 6), Pick(RiskLevelService.Score(new() { Signal(RiskStrength.High), Signal(RiskStrength.High) }, new())));
        Assert.Equal((RiskLevel.High, 6), Pick(RiskLevelService.Score(new() { Signal(RiskStrength.High) }, new() { Finding("Hail isn't covered") })));
        Assert.Equal((RiskLevel.Medium, 4), Pick(RiskLevelService.Score(new() { Signal(RiskStrength.Medium) }, new() { Finding() })));

        // A resolved or minor finding doesn't count.
        Assert.Equal(0, RiskLevelService.Score(new(), new() { Finding() with { Minor = true } }).Score);

        var (_, _, reasons) = RiskLevelService.Score(new() { Signal(RiskStrength.Medium, "PDF edited"), Signal(RiskStrength.High, "Same VIN") }, new());
        Assert.Equal(new[] { "Same VIN", "PDF edited" }, reasons.Select(r => r.Text).ToArray());   // most points first
    }

    private static (RiskLevel, int) Pick((RiskLevel Level, int Score, List<RiskReason> Reasons) r) => (r.Level, r.Score);

    // A New claim on a junior adjuster whose estimate is the same file as another customer's,
    // with the same VIN: two High signals.
    private static (ApplicationDbContext Context, TestSeed Seed, Claim Claim, Employee Junior, RiskLevelService Service) Setup(ClaimStatus status = ClaimStatus.New)
    {
        var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var junior = new Employee
        {
            FirstName = "Jo", LastName = "Junior", Email = "jo@test.com", Role = EmployeeRole.Adjuster, AdjusterLevel = AdjusterLevel.Junior,
            Department = seed.Department, DailyCapacity = 5, IsActive = true,
        };
        context.Employees.Add(junior);
        Claim New(string number, Customer customer, Vehicle vehicle, Policy policy, Employee adjuster) => new()
        {
            Auto = new AutoClaimDetails { Vehicle = vehicle, OwnVehicleDamaged = true },
            ClaimNumber = number, Policy = policy, Customer = customer, Department = seed.Department, AssignedEmployee = adjuster,
            IncidentType = IncidentType.CollisionWithVehicleOrObject, IncidentTypeLabel = "Collision", IncidentDescription = "Rear-ended.",
            IncidentDate = new DateOnly(2026, 9, 1), IncidentTime = new TimeOnly(9, 0), IncidentLocation = "Edison, NJ", Status = status,
        };
        var claim = New("CLM-RISK", seed.CustomerA, seed.VehicleA, seed.PolicyA, junior);
        var other = New("CLM-OTHER", seed.CustomerB, seed.VehicleB, seed.PolicyB, seed.Adjuster);
        context.Claims.AddRange(claim, other);
        context.SaveChanges();

        var estimate = new RepairEstimateExtraction("Bayside Auto Body", "E-1", "2026-09-02", null, null, null, seed.VehicleA.VIN, 2024, "Toyota", "Camry", 900m,
            new List<ExtractedRepairLine> { new("Rear bumper cover", null, 900m) }, new List<string>(), "2026-09-01", "Collision", "Rear");
        foreach (var c in new[] { claim, other })
        {
            context.ClaimDocuments.Add(new ClaimDocument
            {
                ClaimId = c.Id, DocumentType = ClaimDocumentType.RepairEstimate, FileName = "estimate.pdf", StoragePath = $"uploads/{c.Id}/estimate.pdf",
                FileHash = "SAMEFILE", ReadStatus = DocumentAnalysisStatus.Completed, ReadCheck = DocumentReadCheck.Confirmed,
                ExtractedJson = JsonSerializer.Serialize(estimate, Json),
            });
        }
        context.SaveChanges();

        var logger = new ActivityLogger(context, new HttpContextAccessor { HttpContext = new DefaultHttpContext() });
        var storage = new LocalFileStorage(Path.Combine(Path.GetTempPath(), "claimsphere-risklevel-" + Guid.NewGuid()));
        var service = new RiskLevelService(context, new EvidenceCheckService(context, logger), new RiskSignalService(context, storage),
            new AssignmentService(context), logger);
        return (context, seed, claim, junior, service);
    }

    [Fact]
    public async Task A_high_risk_new_claim_is_kept_with_reasons_and_moves_to_a_senior_adjuster()
    {
        var (context, seed, claim, _, service) = Setup();

        var risk = await service.UpdateAsync(claim.Id);

        Assert.Equal(RiskLevel.High, risk.Level);
        Assert.Equal(7, risk.Score);   // two High signals, and a Low one: reported more than 30 days after the incident
        Assert.Equal(2, risk.Reasons.Count(r => r.Kind == "High signal"));
        var saved = context.Claims.Single(c => c.Id == claim.Id);
        Assert.Equal(RiskLevel.High, saved.RiskLevel);
        Assert.Equal(seed.Adjuster.Id, saved.AssignedEmployeeId);   // the senior adjuster
        Assert.Contains(context.ActivityLogs, a => a.Action == ActivityAction.ClaimAssigned && a.Reason!.StartsWith("High risk"));
    }

    [Fact]
    public async Task The_startup_backfill_works_out_levels_without_moving_claims()
    {
        var (context, _, claim, junior, service) = Setup();

        await service.BackfillAsync();

        var saved = context.Claims.Single(c => c.Id == claim.Id);
        Assert.Equal(RiskLevel.High, saved.RiskLevel);
        Assert.NotNull(saved.RiskUpdatedAt);
        Assert.Equal(junior.Id, saved.AssignedEmployeeId);   // only new evidence moves a claim
    }

    [Fact]
    public async Task A_claim_under_review_stays_with_its_adjuster()
    {
        var (context, _, claim, junior, service) = Setup(ClaimStatus.UnderReview);

        await service.UpdateAsync(claim.Id);

        Assert.Equal(junior.Id, context.Claims.Single(c => c.Id == claim.Id).AssignedEmployeeId);
    }

    [Fact]
    public async Task An_investigation_needs_reasons_blocks_approval_and_is_kept_as_history()
    {
        var (context, seed, claim, junior, service) = Setup(ClaimStatus.UnderReview);

        Assert.Equal("Write why it needs investigating (at least 10 characters).", await service.OpenInvestigationAsync(claim.Id, "fishy", junior.Id));
        Assert.Null(await service.OpenInvestigationAsync(claim.Id, "Same VIN on another customer's claim.", junior.Id));
        Assert.True(context.Claims.Single(c => c.Id == claim.Id).UnderInvestigation);
        Assert.Equal("This claim is already under investigation.", await service.OpenInvestigationAsync(claim.Id, "Again and again.", junior.Id));

        var controller = TestClaimsController.Build(context, TestPrincipal.ForEmployee(junior.Id, "Adjuster"));
        var blocked = Assert.IsType<BadRequestObjectResult>(await controller.Approve(claim.Id, new ApproveClaimRequest(DecisionType.Full, "Approved.", "Fine.")));
        Assert.StartsWith("Approval is blocked while the claim is under investigation", (string)blocked.Value!);

        Assert.Null(await service.CloseInvestigationAsync(claim.Id, InvestigationOutcome.Cleared, "The car was sold; the other claim was the previous owner's.", junior.Id));
        var risk = await service.UpdateAsync(claim.Id);
        Assert.False(risk.UnderInvestigation);
        Assert.Equal(InvestigationOutcome.Cleared, Assert.Single(risk.History).Outcome);
        Assert.Contains(context.ActivityLogs, a => a.Action == ActivityAction.InvestigationClosed && a.NewState == "Cleared");
    }

    [Fact]
    public async Task Approving_a_high_risk_claim_needs_a_note()
    {
        var (context, _, claim, junior, service) = Setup(ClaimStatus.UnderReview);
        await service.UpdateAsync(claim.Id);
        var controller = TestClaimsController.Build(context, TestPrincipal.ForEmployee(junior.Id, "Adjuster"));

        var refused = Assert.IsType<BadRequestObjectResult>(await controller.Approve(claim.Id, new ApproveClaimRequest(DecisionType.Full, "Approved.", "Fine.")));

        Assert.StartsWith("This claim is High risk", (string)refused.Value!);
    }
}
