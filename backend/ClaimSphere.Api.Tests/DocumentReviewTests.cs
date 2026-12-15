using ClaimSphere.Api.Controllers;
using ClaimSphere.Api.Data;
using ClaimSphere.Api.Models;
using ClaimSphere.Api.Services;
using ClaimSphere.Api.Services.Ai;
using ClaimSphere.Api.Tests.Helpers;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;
using Claim = ClaimSphere.Api.Models.Claim;

namespace ClaimSphere.Api.Tests;

// A2b: every claim document has a ClaimSphere review (layout rules, or a photo's camera data)
// and an AI review (what the chosen AI read). What was read at upload becomes the first review;
// the adjuster can run either one again. Both are compared with the claim; neither changes it.
public class DocumentReviewTests : IDisposable
{
    private readonly string _storageRoot = Path.Combine(Path.GetTempPath(), "claimsphere-reviews-" + Guid.NewGuid());
    private readonly LocalFileStorage _storage;

    public DocumentReviewTests()
    {
        _storage = new LocalFileStorage(_storageRoot);
    }

    public void Dispose()
    {
        if (Directory.Exists(_storageRoot))
        {
            Directory.Delete(_storageRoot, recursive: true);
        }
    }

    private const string MarcusReport = "intake/3-marcus-sideswipe-report-later/later/model-y-police-report.pdf";
    private const string JordanEstimate = "intake/1-jordan-rear-end-complete/camry-repair-estimate.pdf";

    // What a test AI "reads" from Marcus's police report: the same facts, but a different time.
    private const string AiPoliceReading = """
        {"reportNumber":"WPD-AI-1","date":"2026-10-01","time":"10:15","locationText":"US-9 Southbound near Exit 135, Woodbridge, NJ 07095",
         "street":null,"city":"Woodbridge","state":"NJ","zip":"07095","crashType":"Sideswipe","driverName":null,"vin":null,"plate":null,
         "otherParty":null,"otherInsurer":null,"injuries":false,"injuryDetails":null,"otherPropertyDamaged":true,"otherPropertyDetails":null,
         "towed":false,"narrative":"Vehicle 2 drifted into Vehicle 1.","officer":"Ofc. Test"}
        """;

    private static IFormFile File(string relative)
    {
        var bytes = System.IO.File.ReadAllBytes(DraftDocumentReadingTests.Sample(Path.GetFileName(relative), Path.GetDirectoryName(relative)!));
        return new FormFile(new MemoryStream(bytes), 0, bytes.Length, "File", Path.GetFileName(relative));
    }

    private static Claim AddClaim(ApplicationDbContext context, TestSeed seed, ClaimStatus status = ClaimStatus.UnderReview)
    {
        var claim = new Claim
        {
            Auto = new AutoClaimDetails { Vehicle = seed.VehicleA, OwnVehicleDamaged = true, OtherPropertyDamaged = true, DamagedArea = "Rear" },
            ClaimNumber = "CLM-REV", Policy = seed.PolicyA, Customer = seed.CustomerA, Department = seed.Department,
            AssignedEmployee = seed.Adjuster, IncidentType = IncidentType.CollisionWithVehicleOrObject, IncidentTypeLabel = "Collision",
            IncidentDescription = "Sideswiped", IncidentDate = new DateOnly(2026, 10, 1), IncidentTime = new TimeOnly(8, 15),
            IncidentLocation = "US-9 Southbound near Exit 135, Woodbridge, NJ 07095", EstimatedLossAmount = 3220m,
            PoliceReportStatus = PoliceReportStatus.Pending, Status = status, Severity = ClaimSeverity.Medium,
        };
        context.Claims.Add(claim);
        context.SaveChanges();
        return claim;
    }

    private static AiOptions Options(bool layoutRules = true) => new()
    {
        DefaultProvider = "TestAi",
        MaxAnalysesPerDocument = 5,
        UseLayoutRules = layoutRules,
        Providers =
        {
            ["TestAi"] = new AiProviderOptions
            {
                DisplayName = "Test AI", BaseUrl = "http://test-ai", RequiresToken = false,
                Models = { [AiTasks.DocumentReading] = "vision-model", [AiTasks.EstimateAnalysis] = "vision-model" },
            },
        },
    };

    private DraftDocumentReader Reader(ApplicationDbContext context, FakeAiTextService ai)
    {
        var options = Microsoft.Extensions.Options.Options.Create(Options());
        return new DraftDocumentReader(context, _storage, new AiProviderRegistry(options), ai, options, NullLogger<DraftDocumentReader>.Instance);
    }

    // The customer's upload: read by layout rules (A2), which records the first ClaimSphere review.
    private ClaimDocument Upload(ApplicationDbContext context, TestSeed seed, Claim claim, ClaimDocumentType type, string sample, FakeAiTextService ai)
    {
        TestClaimDocumentsController.Build(context, TestPrincipal.ForCustomer(seed.CustomerA.Id), _storage, Reader(context, ai))
            .UploadDocument(new UploadClaimDocumentRequest { ClaimId = claim.Id, DocumentType = type, File = File(sample) })
            .GetAwaiter().GetResult();
        return context.ClaimDocuments.Single(d => d.DocumentType == type);
    }

    private DocumentAnalysisController Adjuster(ApplicationDbContext context, TestSeed seed, FakeAiTextService ai)
    {
        var http = new DefaultHttpContext { User = TestPrincipal.ForEmployee(seed.Adjuster.Id, "Adjuster") };
        var logger = new ActivityLogger(context, new HttpContextAccessor { HttpContext = http });
        var options = Microsoft.Extensions.Options.Options.Create(Options());
        var registry = new AiProviderRegistry(options);
        var evaluation = new ClaimEvaluationService(context, logger, new RepairBenchmarkService(context), Microsoft.Extensions.Options.Options.Create(new EvaluationOptions()));
        var analyses = new DocumentAnalysisService(context, _storage, registry, ai, logger, evaluation, options, NullLogger<DocumentAnalysisService>.Instance);
        var reviews = new DocumentReviewService(context, _storage, registry, Reader(context, ai), analyses, logger, options);
        return new DocumentAnalysisController(context, analyses, reviews) { ControllerContext = new ControllerContext { HttpContext = http } };
    }

    private static DocumentReviewsDto ReviewsOf(DocumentAnalysisController controller, Claim claim, ClaimDocument document) =>
        Assert.IsType<List<DocumentReviewsDto>>(Assert.IsType<OkObjectResult>(controller.GetReviews(claim.Id).GetAwaiter().GetResult()).Value)
            .Single(r => r.ClaimDocumentId == document.Id);

    [Fact]
    public void ALateUpload_ReadByLayoutRules_BecomesTheClaimSphereReview()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var claim = AddClaim(context, seed);
        var ai = new FakeAiTextService();
        var document = Upload(context, seed, claim, ClaimDocumentType.PoliceReport, MarcusReport, ai);

        var reviews = ReviewsOf(Adjuster(context, seed, ai), claim, document);

        Assert.NotNull(reviews.ClaimSphere);
        Assert.Null(reviews.Ai);
        Assert.Equal(DocumentReviewKind.ClaimSphere, reviews.ClaimSphere!.Kind);
        Assert.True(reviews.ClaimSphere.AtSubmission);
        Assert.Equal(ComparisonResult.Match, reviews.ClaimSphere.Rows.Single(r => r.Field == "Time").Result);
        Assert.Empty(ai.Prompts); // no AI was called
    }

    [Fact]
    public async Task AnAiReview_IsStoredBesideTheClaimSphereReview_AndIsntCountedForTheCustomer()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var claim = AddClaim(context, seed);
        var ai = new FakeAiTextService { Response = AiPoliceReading };
        var document = Upload(context, seed, claim, ClaimDocumentType.PoliceReport, MarcusReport, ai);
        var controller = Adjuster(context, seed, ai);

        Assert.IsType<OkObjectResult>(await controller.RunReview(document.Id, DocumentReviewKind.Ai, "TestAi", CancellationToken.None));

        var reviews = ReviewsOf(controller, claim, document);
        Assert.Equal("TestAi", reviews.Ai!.Provider);
        Assert.False(reviews.Ai.AtSubmission);
        Assert.Equal("Report WPD-AI-1 · Ofc. Test", reviews.Ai.Summary);
        Assert.Equal(ComparisonResult.Mismatch, reviews.Ai.Rows.Single(r => r.Field == "Time").Result); // 10:15 vs 8:15
        Assert.False(reviews.Ai.CanConfirm);
        Assert.Equal(ComparisonResult.Match, reviews.ClaimSphere!.Rows.Single(r => r.Field == "Time").Result);
        Assert.Empty(context.AiUsageRecords); // the adjuster's review isn't the customer's reading
        Assert.Equal(new TimeOnly(8, 15), context.Claims.Single().IncidentTime); // nothing on the claim changed
    }

    [Fact]
    public async Task AFailedAiReview_SaysWhy_AndKeepsTheEarlierReviews()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var claim = AddClaim(context, seed);
        var ai = new FakeAiTextService();
        var document = Upload(context, seed, claim, ClaimDocumentType.PoliceReport, MarcusReport, ai);
        ai.Throw = new AiUnavailableException("busy");
        var controller = Adjuster(context, seed, ai);

        var result = Assert.IsType<BadRequestObjectResult>(await controller.RunReview(document.Id, DocumentReviewKind.Ai, null, CancellationToken.None));

        Assert.Contains("couldn't review it right now", (string)result.Value!);
        var reviews = ReviewsOf(controller, claim, document);
        Assert.NotNull(reviews.ClaimSphere);
        Assert.Null(reviews.Ai);
        Assert.Contains(context.ActivityLogs, a => a.Action == ActivityAction.AiAnalysisFailed);
    }

    [Fact]
    public async Task ConfirmingAPoliceReportReview_MarksTheDocumentReviewed_AndFlagNeedsANote()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var claim = AddClaim(context, seed);
        claim.Auto!.Vehicle.VIN = "7SACS24Y2RF000004"; // Marcus's Model Y, so every row matches
        context.SaveChanges();
        var ai = new FakeAiTextService();
        var document = Upload(context, seed, claim, ClaimDocumentType.PoliceReport, MarcusReport, ai);
        var controller = Adjuster(context, seed, ai);
        var review = ReviewsOf(controller, claim, document).ClaimSphere!;

        var flag = Assert.IsType<BadRequestObjectResult>(await controller.Review(review.Id, new ReviewAnalysisRequest(AnalysisReviewOutcome.Flagged, " ")));
        Assert.Equal("A note is required when flagging the police report.", flag.Value);

        Assert.IsType<OkObjectResult>(await controller.Review(review.Id, new ReviewAnalysisRequest(AnalysisReviewOutcome.Confirmed, null)));
        Assert.Equal(DocumentReviewStatus.Reviewed, context.ClaimDocuments.Single().ReviewStatus);
        Assert.Equal(AnalysisReviewOutcome.Confirmed, ReviewsOf(controller, claim, document).ClaimSphere!.ReviewOutcome);
    }

    [Fact]
    public async Task AnEstimate_CanBeReviewedWhileNew_AndItsLinesAreAddedOnlyOnce()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var claim = AddClaim(context, seed, ClaimStatus.New);
        var ai = new FakeAiTextService();
        var document = Upload(context, seed, claim, ClaimDocumentType.RepairEstimate, JordanEstimate, ai);
        var controller = Adjuster(context, seed, ai);

        // Read at upload: the ClaimSphere review is already there; the AI review runs on demand.
        var reviews = ReviewsOf(controller, claim, document);
        Assert.Equal(LayoutReading.Provider, reviews.ClaimSphere!.Provider);
        Assert.Null(reviews.Ai);
        Assert.Equal(DocumentAnalysisService.AnalysisType, context.DocumentAnalyses.Single().AnalysisType);
        Assert.True(reviews.ClaimSphere.LineCount > 0);

        ai.Response = System.Text.Json.JsonSerializer.Serialize(
            LayoutReading.ReadEstimate(EstimateContent.ExtractPdfText(System.IO.File.ReadAllBytes(
                DraftDocumentReadingTests.Sample("camry-repair-estimate.pdf", "intake/1-jordan-rear-end-complete")))!),
            new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
        Assert.IsType<OkObjectResult>(await controller.RunReview(document.Id, DocumentReviewKind.Ai, null, CancellationToken.None));
        Assert.Equal("TestAi", ReviewsOf(controller, claim, document).Ai!.Provider);
        Assert.Single(ai.Prompts); // the AI review never falls back to layout rules

        // The Evaluation tab sees one analysis per estimate, and once its lines are added the other review can't add them again.
        var latest = await Adjuster(context, seed, ai).GetForClaim(claim.Id);
        Assert.Single(Assert.IsType<List<DocumentAnalysisDto>>(Assert.IsType<OkObjectResult>(latest).Value));
        var applied = context.DocumentAnalyses.First();
        applied.AppliedToEvaluationAt = DateTime.UtcNow;
        var other = context.DocumentAnalyses.OrderBy(a => a.Id).Last();
        other.Status = DocumentAnalysisStatus.Reviewed;
        other.ReviewOutcome = AnalysisReviewOutcome.Confirmed;
        context.SaveChanges();
        var again = Assert.IsType<BadRequestObjectResult>(await controller.ApplyToEvaluation(other.Id, null));
        Assert.Equal("This estimate's lines were already added to the evaluation.", again.Value);
    }

    [Fact]
    public void APhotosCameraData_IsTheClaimSphereReview_AndWhatTheAiSaw_IsTheAiReview()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var claim = AddClaim(context, seed);
        var document = new ClaimDocument
        {
            Claim = claim, DocumentType = ClaimDocumentType.DamagePhoto, FileName = "rear.jpg", StoragePath = "uploads/x/rear.jpg",
            ReadStatus = DocumentAnalysisStatus.Completed, ReadProvider = "TestAi", ReadModel = "vision-model", ReadPromptVersion = PhotoPrompt.Version,
            ExtractedJson = """{"showsVehicleDamage":true,"damagedArea":"Rear","damageDescription":"Rear bumper dented.","plate":null,"takenAt":"2026-09-28T10:00","placeCity":"Newark","placeState":"NJ","placeZip":"07102","warnings":[]}""",
        };
        context.ClaimDocuments.Add(document);

        DocumentReviewService.RecordFromReading(context, document, claim);
        context.SaveChanges();

        var analyses = context.DocumentAnalyses.ToList();
        var camera = analyses.Single(a => a.Provider == DocumentReviewService.CameraProvider);
        var seen = analyses.Single(a => a.Provider == "TestAi");
        Assert.Equal(DocumentReviewService.PhotoType, camera.AnalysisType);
        Assert.Contains("\"Photo taken\"", camera.ComparisonJson);
        Assert.Contains("\"Place\"", camera.ComparisonJson);
        Assert.DoesNotContain("Damaged area", camera.ComparisonJson);
        Assert.Contains("Damaged area", seen.ComparisonJson);
        Assert.DoesNotContain("Photo taken", seen.ComparisonJson);
        // Taken 3 days before the incident, 20 miles away: both are differences.
        Assert.Contains("\"result\":1", camera.ComparisonJson);
    }

    [Fact]
    public async Task AClosedClaimsDocuments_CantBeReviewedAgain()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var claim = AddClaim(context, seed);
        var ai = new FakeAiTextService();
        var document = Upload(context, seed, claim, ClaimDocumentType.PoliceReport, MarcusReport, ai);
        claim.Status = ClaimStatus.Approved;
        context.SaveChanges();

        var result = Assert.IsType<BadRequestObjectResult>(
            await Adjuster(context, seed, ai).RunReview(document.Id, DocumentReviewKind.ClaimSphere, null, CancellationToken.None));
        Assert.Equal("The claim must be New or Under Review to review its documents.", result.Value);
    }
}
