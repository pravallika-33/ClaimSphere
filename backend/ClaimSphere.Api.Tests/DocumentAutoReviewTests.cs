using System.Text.Json;
using ClaimSphere.Api.Data;
using ClaimSphere.Api.Models;
using ClaimSphere.Api.Services;
using ClaimSphere.Api.Services.Ai;
using ClaimSphere.Api.Tests.Helpers;
using Microsoft.AspNetCore.Http;
using Xunit;
using Claim = ClaimSphere.Api.Models.Claim;

namespace ClaimSphere.Api.Tests;

// B1c: a document is reviewed automatically when its two readings agree (or ClaimSphere's rules
// read it alone) and nothing points at it; otherwise it needs the adjuster, with the reason.
public class DocumentAutoReviewTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly DateOnly Day = new(2026, 10, 2);

    private static RepairEstimateExtraction Estimate(string loss = "2026-10-02", string vin = "TESTVINA000000001") =>
        new("Bayside Auto Body", "E-1", "2026-10-04", "Ann Test", null, null, vin, 2024, "Toyota", "Camry", 1640m,
            new List<ExtractedRepairLine> { new("Rear bumper cover repair", null, 1640m) }, new List<string>(), loss, "Collision", "Rear");

    private static (ApplicationDbContext Context, TestSeed Seed, Claim Claim, DocumentAutoReview Service) Setup()
    {
        var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var claim = new Claim
        {
            Auto = new AutoClaimDetails { Vehicle = seed.VehicleA, OwnVehicleDamaged = true, DamagedArea = "Rear" },
            ClaimNumber = "CLM-AR", Policy = seed.PolicyA, Customer = seed.CustomerA, Department = seed.Department,
            AssignedEmployee = seed.Adjuster, IncidentType = IncidentType.CollisionWithVehicleOrObject, IncidentTypeLabel = "Collision",
            IncidentDescription = "Rear-ended at a red light.", IncidentDate = Day, IncidentTime = new TimeOnly(17, 20),
            IncidentLocation = "Route 1, Edison, NJ 08817", Status = ClaimStatus.UnderReview,
        };
        context.Claims.Add(claim);
        context.SaveChanges();
        var logger = new ActivityLogger(context, new HttpContextAccessor { HttpContext = new DefaultHttpContext() });
        var storage = new LocalFileStorage(Path.Combine(Path.GetTempPath(), "claimsphere-autoreview-" + Guid.NewGuid()));
        return (context, seed, claim, new DocumentAutoReview(context, new EvidenceCheckService(context, logger), new RiskSignalService(context, storage)));
    }

    private static ClaimDocument Document(ApplicationDbContext context, Claim claim, ClaimDocumentType type, string name)
    {
        var document = new ClaimDocument { ClaimId = claim.Id, DocumentType = type, FileName = name, StoragePath = $"uploads/x/{name}" };
        context.ClaimDocuments.Add(document);
        context.SaveChanges();
        return document;
    }

    private static void Reading(ApplicationDbContext context, ClaimDocument document, string provider, object extraction) =>
        context.DocumentAnalyses.Add(new DocumentAnalysis
        {
            ClaimDocumentId = document.Id, ClaimId = document.ClaimId, Status = DocumentAnalysisStatus.Completed, Provider = provider,
            ExtractedJson = JsonSerializer.Serialize(extraction, extraction.GetType(), Json),
        });

    [Fact]
    public async Task An_estimate_read_by_claimsphere_alone_is_reviewed_automatically()
    {
        var (context, _, claim, service) = Setup();
        var estimate = Document(context, claim, ClaimDocumentType.RepairEstimate, "estimate.pdf");
        Reading(context, estimate, LayoutReading.Provider, Estimate());
        context.SaveChanges();

        var state = Assert.Single(await service.RunAsync(claim.Id));

        Assert.True(state.ReviewedAutomatically);
        Assert.Null(state.NeedsReview);
        Assert.Equal(DocumentReviewStatus.Reviewed, context.ClaimDocuments.Single().ReviewStatus);
        Assert.Null(context.ClaimDocuments.Single().ReviewedByEmployeeId);
        // Its reading is confirmed too, so the lines can go to the evaluation.
        var reading = context.DocumentAnalyses.Single();
        Assert.Equal(AnalysisReviewOutcome.Confirmed, reading.ReviewOutcome);
        Assert.Equal(DocumentAnalysisStatus.Reviewed, reading.Status);
        Assert.Null(reading.ReviewedByEmployeeId);

        // Once confirmed, the reading still counts: the next run keeps it reviewed and shows it.
        var again = Assert.Single(await service.RunAsync(claim.Id));
        Assert.True(again.ReviewedAutomatically);
        Assert.Contains(again.Readings, r => r.Field == "VIN");
        Assert.NotNull(again.ClaimSphereReviewId);
    }

    [Fact]
    public async Task Readings_that_disagree_need_the_adjuster()
    {
        var (context, _, claim, service) = Setup();
        var estimate = Document(context, claim, ClaimDocumentType.RepairEstimate, "estimate.pdf");
        Reading(context, estimate, LayoutReading.Provider, Estimate());
        Reading(context, estimate, "Groq", Estimate(loss: "2026-10-20"));
        context.SaveChanges();

        var state = Assert.Single(await service.RunAsync(claim.Id));

        Assert.Equal("The two readings disagree on: Date of loss", state.NeedsReview);
        Assert.False(state.Readings.Single(r => r.Field == "Date of loss").Agree);
        Assert.True(state.Readings.Single(r => r.Field == "VIN").Agree);
        Assert.Equal(DocumentReviewStatus.PendingReview, context.ClaimDocuments.Single().ReviewStatus);
    }

    [Fact]
    public async Task A_photo_nobody_has_seen_needs_the_adjuster_and_an_ai_reading_clears_it()
    {
        var (context, _, claim, service) = Setup();
        var photo = Document(context, claim, ClaimDocumentType.DamagePhoto, "rear.jpg");
        var camera = new PhotoExtraction(null, null, null, null, "2026-10-02T17:35", 40.5, -74.4, null, "Edison", "NJ", "08817", new List<string>());
        Reading(context, photo, DocumentReviewService.CameraProvider, camera);
        context.SaveChanges();

        Assert.Equal("Nobody has seen what the photo shows yet (no AI reading)", Assert.Single(await service.RunAsync(claim.Id)).NeedsReview);

        Reading(context, photo, "Groq", camera with { ShowsVehicleDamage = true, DamagedArea = "Rear", DamageKind = "Impact" });
        context.SaveChanges();
        Assert.True(Assert.Single(await service.RunAsync(claim.Id)).ReviewedAutomatically);
    }

    [Fact]
    public async Task What_the_evidence_check_points_at_needs_the_adjuster_and_an_automatic_review_is_taken_back()
    {
        var (context, _, claim, service) = Setup();
        var estimate = Document(context, claim, ClaimDocumentType.RepairEstimate, "estimate.pdf");
        Reading(context, estimate, LayoutReading.Provider, Estimate());
        context.SaveChanges();
        Assert.True(Assert.Single(await service.RunAsync(claim.Id)).ReviewedAutomatically);

        // The estimate is read again and now shows another car: the evidence check points at it.
        context.DocumentAnalyses.RemoveRange(context.DocumentAnalyses);
        Reading(context, estimate, LayoutReading.Provider, Estimate(vin: "OTHERVIN000000009"));
        context.SaveChanges();

        var state = Assert.Single(await service.RunAsync(claim.Id));
        Assert.StartsWith("The evidence check points at it", state.NeedsReview);
        Assert.Equal(DocumentReviewStatus.PendingReview, context.ClaimDocuments.Single().ReviewStatus);
        Assert.False(context.ClaimDocuments.Single().ReviewedAutomatically);
    }

    [Fact]
    public async Task The_adjusters_own_review_or_flag_is_never_changed()
    {
        var (context, seed, claim, service) = Setup();
        var flagged = Document(context, claim, ClaimDocumentType.RepairEstimate, "estimate.pdf");
        flagged.ReviewStatus = DocumentReviewStatus.NeedsAttention;
        flagged.ReviewedByEmployeeId = seed.Adjuster.Id;
        Reading(context, flagged, LayoutReading.Provider, Estimate());
        var other = Document(context, claim, ClaimDocumentType.Other, "insurance-card.jpg");
        context.SaveChanges();

        var states = await service.RunAsync(claim.Id);

        Assert.Equal(DocumentReviewStatus.NeedsAttention, context.ClaimDocuments.Single(d => d.Id == flagged.Id).ReviewStatus);
        Assert.Equal("ClaimSphere doesn't read this kind of document", states.Single(s => s.ClaimDocumentId == other.Id).NeedsReview);
    }
}
