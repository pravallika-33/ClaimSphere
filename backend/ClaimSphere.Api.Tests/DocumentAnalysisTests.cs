using System.Security.Claims;
using ClaimSphere.Api.Controllers;
using ClaimSphere.Api.Data;
using ClaimSphere.Api.Models;
using ClaimSphere.Api.Services;
using ClaimSphere.Api.Services.Ai;
using ClaimSphere.Api.Tests.Helpers;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Xunit;
using Claim = ClaimSphere.Api.Models.Claim;

namespace ClaimSphere.Api.Tests;

// AI repair estimate analysis: the AI reads (fake here, so no network or credit), ClaimSphere
// compares with its records, the adjuster confirms / flags / rejects, and confirmed lines reach
// the evaluation as Needs review. A real sample PDF is used, so text extraction runs for real.
public class DocumentAnalysisTests : IDisposable
{
    private readonly string _storageRoot = Path.Combine(Path.GetTempPath(), "claimsphere-analysis-" + Guid.NewGuid());
    private readonly LocalFileStorage _storage;

    public DocumentAnalysisTests()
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

    private const string CleanReading = """
        {"shopName":"Northgate Collision Center","estimateNumber":"E-31044","estimateDate":"2026-09-19",
         "customerName":"Ann Test","claimNumber":"CLM-TEST-DA","policyNumber":null,
         "vin":"TESTVINA000000001","vehicleYear":2024,"vehicleMake":"Toyota","vehicleModel":"Camry","total":"$3,500.00",
         "lines":[{"description":"Front bumper cover","category":"BodyExterior","amount":1200},
                  {"description":"Windshield","category":"Glass","amount":"$1,800.00"},
                  {"description":"Oil change","category":"Other","amount":150},
                  {"description":"Headlamp","category":"Lighting","amount":350}]}
        """;

    private static string SamplePdf()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var path = Path.Combine(dir.FullName, "sample-documents", "CL09", "attached", "ioniq5-repair-estimate.pdf");
            if (File.Exists(path))
            {
                return path;
            }
        }

        throw new FileNotFoundException("Sample estimate PDF not found.");
    }

    private sealed record Setup(TestSeed Seed, Claim Claim, ClaimDocument Estimate, FakeAiTextService Ai, ApplicationDbContext Context);

    private Setup Build(ApplicationDbContext context, ClaimStatus status = ClaimStatus.UnderReview,
        ClaimDocumentType type = ClaimDocumentType.RepairEstimate, string fileName = "estimate.pdf", byte[]? content = null)
    {
        var seed = TestSeed.Build(context);
        var claim = new Claim
        {
            Auto = new AutoClaimDetails { Vehicle = seed.VehicleA, OwnVehicleDamaged = true },
            ClaimNumber = "CLM-TEST-DA",
            Policy = seed.PolicyA, // 2024 Toyota Camry, TESTVINA000000001, Standard
            Customer = seed.CustomerA, // Ann Test
            Department = seed.Department,
            AssignedEmployee = seed.Adjuster,
            IncidentType = IncidentType.CollisionWithVehicleOrObject,
            IncidentTypeLabel = "Collision",
            IncidentDescription = "Front-end collision",
            IncidentDate = new DateOnly(2026, 9, 1),
            IncidentTime = new TimeOnly(9, 0),
            IncidentLocation = "123 Test St",
            EstimatedLossAmount = 3400m,
            PoliceReportStatus = PoliceReportStatus.Available,
            Status = status,
            Severity = ClaimSeverity.Low,
            VerificationCompletedAt = DateTime.UtcNow,
        };
        context.Claims.Add(claim);
        context.ClaimCoverages.Add(new ClaimCoverage { Claim = claim, PolicyCoverage = seed.PolicyACollision });
        var storagePath = $"uploads/test/{Guid.NewGuid()}{Path.GetExtension(fileName)}";
        var estimate = new ClaimDocument
        {
            Claim = claim, DocumentType = type, FileName = fileName, StoragePath = storagePath,
            IsVisibleToCustomer = true, ReviewStatus = DocumentReviewStatus.Reviewed,
        };
        context.ClaimDocuments.Add(estimate);
        context.SaveChanges();

        using var bytes = new MemoryStream(content ?? File.ReadAllBytes(SamplePdf()));
        _storage.SaveAsync(bytes, storagePath).GetAwaiter().GetResult();
        return new Setup(seed, claim, estimate, new FakeAiTextService { Response = CleanReading }, context);
    }

    private static AiProviderRegistry Registry() => new(Options.Create(new AiOptions
    {
        DefaultProvider = "TestAi",
        MaxAnalysesPerDocument = 3,
        Providers =
        {
            ["TestAi"] = new AiProviderOptions
            {
                DisplayName = "Test AI", BaseUrl = "http://test-ai", RequiresToken = false,
                Models = { [AiTasks.ClaimSummary] = "text-model", [AiTasks.EstimateAnalysis] = "vision-model" },
            },
        },
    }));

    private DocumentAnalysisController Controller(Setup s, ClaimsPrincipal user, bool layoutRules = false, IEstimateReader? estimates = null)
    {
        var http = new DefaultHttpContext { User = user };
        var logger = new ActivityLogger(s.Context, new HttpContextAccessor { HttpContext = http });
        var registry = Registry();
        var evaluation = new ClaimEvaluationService(s.Context, logger, new RepairBenchmarkService(s.Context), Options.Create(new EvaluationOptions()));
        var service = new DocumentAnalysisService(s.Context, _storage, registry, s.Ai, logger, evaluation,
            // These tests exercise the AI path, so the sample PDF isn't read by layout rules first.
            Options.Create(new AiOptions { MaxAnalysesPerDocument = 3, UseLayoutRules = layoutRules }),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<DocumentAnalysisService>.Instance, estimates);
        var aiOptions = Options.Create(new AiOptions { MaxAnalysesPerDocument = 3, UseLayoutRules = layoutRules });
        var reader = new DraftDocumentReader(s.Context, _storage, registry, s.Ai, aiOptions,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<DraftDocumentReader>.Instance, estimateReader: estimates);
        var reviews = new DocumentReviewService(s.Context, _storage, registry, reader, service, logger, aiOptions);
        return new DocumentAnalysisController(s.Context, service, reviews) { ControllerContext = new ControllerContext { HttpContext = http } };
    }

    private static ClaimsPrincipal Adjuster(Setup s) => TestPrincipal.ForEmployee(s.Seed.Adjuster.Id, "Adjuster");

    private static DocumentAnalysisDto Analysis(IActionResult result) =>
        Assert.IsType<DocumentAnalysisDto>(Assert.IsType<OkObjectResult>(result).Value);

    private static string Error(IActionResult result) => (string)Assert.IsType<BadRequestObjectResult>(result).Value!;

    [Fact]
    public async Task Analyze_ReadsThePdfText_AndComparesItWithTheClaim()
    {
        using var context = TestDb.Create();
        var s = Build(context);

        var analysis = Analysis(await Controller(s, Adjuster(s)).Analyze(s.Estimate.Id, null, false, CancellationToken.None));

        var prompt = Assert.Single(s.Ai.Prompts);
        Assert.Contains("Northgate Collision Center", prompt); // text really came out of the PDF
        Assert.Contains("KM8CS24K8RU000007", prompt);
        Assert.Null(Assert.Single(s.Ai.Images));
        Assert.Equal("vision-model", Assert.Single(s.Ai.Models));

        Assert.Equal(DocumentAnalysisStatus.Completed, analysis.Status);
        Assert.Equal("TestAi", analysis.Provider);
        Assert.Equal(4, analysis.Extraction!.Lines.Count);
        Assert.Equal(1800m, analysis.Extraction.Lines[1].Amount); // "$1,800.00" understood
        Assert.Null(analysis.Extraction.Lines[2].Category);        // "Other" → no category
        Assert.Equal(3500m, analysis.Extraction.Total);
        ComparisonResult Result(string field) => analysis.Comparison.Single(r => r.Field == field).Result;
        Assert.Equal(ComparisonResult.Match, Result("Customer"));
        Assert.Equal(ComparisonResult.Match, Result("VIN"));
        Assert.Equal(ComparisonResult.Match, Result("Vehicle"));
        Assert.Equal(ComparisonResult.Match, Result("Claim number"));
        Assert.Equal(ComparisonResult.Context, Result("Estimate total"));
        Assert.True(analysis.CanConfirm);
        Assert.Single(context.ActivityLogs, a => a.Action == ActivityAction.AiAnalysisGenerated);
    }

    // Stage 14: the same analysis with the Python reader asking the AI. ClaimSphere checks and compares its answer
    // exactly as before, and the C# AI client is not used.
    [Fact]
    public async Task Analyze_ThroughThePythonReader_IsCheckedAndSavedTheSameWay()
    {
        using var context = TestDb.Create();
        var s = Build(context);
        var python = new EstimateReaderTests.FakePython(_ =>
            EstimateReaderTests.FakePython.Json(System.Net.HttpStatusCode.OK, new { method = "ai", answer = CleanReading }));

        var analysis = Analysis(await Controller(s, Adjuster(s), estimates: EstimateReaderTests.Switch(python, s.Ai))
            .Analyze(s.Estimate.Id, null, false, CancellationToken.None));

        Assert.Empty(s.Ai.Prompts);
        Assert.Contains("estimates/ai?provider=TestAi&model=vision-model", Assert.Single(python.Calls).Request.RequestUri!.ToString());
        Assert.Equal(DocumentAnalysisStatus.Completed, analysis.Status);
        Assert.Equal(("TestAi", "vision-model"), (analysis.Provider, analysis.Model));
        Assert.Equal(3500m, analysis.Extraction!.Total);       // "$3,500.00" checked into a number
        Assert.Equal(4, analysis.Extraction.Lines.Count);
        Assert.Equal(ComparisonResult.Match, analysis.Comparison.Single(r => r.Field == "VIN").Result);
    }

    [Fact]
    public async Task KnownLayout_IsAnalysedByRules_UnlessTheAdjusterPicksAnAi()
    {
        using var context = TestDb.Create();
        var s = Build(context);

        var byRules = Analysis(await Controller(s, Adjuster(s), layoutRules: true).Analyze(s.Estimate.Id, null, false, CancellationToken.None));

        Assert.Empty(s.Ai.Prompts);
        Assert.Equal(DocumentAnalysisStatus.Completed, byRules.Status);
        Assert.Equal(LayoutReading.Provider, byRules.Provider);
        Assert.Equal(11000m, byRules.Extraction!.Total);  // the real CL09 sample estimate
        Assert.Equal(4, byRules.Extraction.Lines.Count);
        Assert.Equal(ComparisonResult.Mismatch, byRules.Comparison.Single(r => r.Field == "VIN").Result); // test claim's car differs
        Assert.Contains(context.ActivityLogs, a => a.Action == ActivityAction.AiAnalysisGenerated && a.NewState!.Contains("layout rules"));

        var again = Analysis(await Controller(s, Adjuster(s), layoutRules: true).Analyze(s.Estimate.Id, null, false, CancellationToken.None));
        Assert.Equal(byRules.Id, again.Id);

        var byAi = Analysis(await Controller(s, Adjuster(s), layoutRules: true).Analyze(s.Estimate.Id, "TestAi", false, CancellationToken.None));
        Assert.Equal("TestAi", byAi.Provider);
        Assert.Single(s.Ai.Prompts);
    }

    [Fact]
    public async Task WrongVehicle_IsAMismatch_ThatCannotBeConfirmed_ButCanBeFlagged()
    {
        using var context = TestDb.Create();
        var s = Build(context);
        s.Ai.Response = CleanReading.Replace("TESTVINA000000001", "5UXCS25X9S0000003").Replace("\"Toyota\"", "\"BMW\"").Replace("\"Camry\"", "\"X5\"");
        var controller = Controller(s, Adjuster(s));

        var analysis = Analysis(await controller.Analyze(s.Estimate.Id, null, false, CancellationToken.None));
        Assert.Equal(ComparisonResult.Mismatch, analysis.Comparison.Single(r => r.Field == "VIN").Result);
        Assert.Equal(ComparisonResult.Mismatch, analysis.Comparison.Single(r => r.Field == "Vehicle").Result);
        Assert.False(analysis.CanConfirm);

        Assert.Contains("does not match", Error(await controller.Review(analysis.Id, new ReviewAnalysisRequest(AnalysisReviewOutcome.Confirmed, null))));
        Assert.Contains("note is required", Error(await controller.Review(analysis.Id, new ReviewAnalysisRequest(AnalysisReviewOutcome.Flagged, " "))));

        var flagged = Analysis(await controller.Review(analysis.Id,
            new ReviewAnalysisRequest(AnalysisReviewOutcome.Flagged, "Estimate lists a different vehicle (2025 BMW X5).")));

        Assert.Equal(AnalysisReviewOutcome.Flagged, flagged.ReviewOutcome);
        var document = await context.ClaimDocuments.FindAsync(s.Estimate.Id);
        Assert.Equal(DocumentReviewStatus.NeedsAttention, document!.ReviewStatus);
        Assert.Equal("Estimate lists a different vehicle (2025 BMW X5).", document.ReviewNote);
        Assert.Single(context.ActivityLogs, a => a.Action == ActivityAction.AiFindingsReviewed);
        Assert.Single(context.ActivityLogs, a => a.Action == ActivityAction.DocumentReviewed);
    }

    [Fact]
    public async Task SameFile_ReusesTheResult_UnlessReanalyzeIsAsked_AndHistoryIsKept()
    {
        using var context = TestDb.Create();
        var s = Build(context);
        var controller = Controller(s, Adjuster(s));

        var first = Analysis(await controller.Analyze(s.Estimate.Id, null, false, CancellationToken.None));
        var again = Analysis(await controller.Analyze(s.Estimate.Id, null, false, CancellationToken.None));
        Assert.Equal(first.Id, again.Id);
        Assert.Single(s.Ai.Prompts);

        var rerun = Analysis(await controller.Analyze(s.Estimate.Id, null, true, CancellationToken.None));
        Assert.NotEqual(first.Id, rerun.Id);
        Assert.Equal(2, s.Ai.Prompts.Count);

        var history = Assert.IsType<DocumentAnalysisHistoryDto>(Assert.IsType<OkObjectResult>(await controller.GetForDocument(s.Estimate.Id)).Value);
        Assert.Equal(rerun.Id, history.Latest!.Id);
        Assert.Equal(2, history.History.Count);

        Analysis(await controller.Analyze(s.Estimate.Id, null, true, CancellationToken.None));
        Assert.Contains("limit per document", Error(await controller.Analyze(s.Estimate.Id, null, true, CancellationToken.None)));
    }

    [Fact]
    public async Task AiFailures_AreRecorded_AndTheAdjusterIsToldToReviewManually()
    {
        using var context = TestDb.Create();
        var s = Build(context);
        var controller = Controller(s, Adjuster(s));

        s.Ai.Throw = new AiUnavailableException("The AI service could not be reached.");
        var down = Analysis(await controller.Analyze(s.Estimate.Id, null, false, CancellationToken.None));
        Assert.Equal(DocumentAnalysisStatus.Failed, down.Status);
        Assert.Contains("review manually", down.ErrorMessage);
        Assert.Null(down.Extraction);
        Assert.Single(context.ActivityLogs, a => a.Action == ActivityAction.AiAnalysisFailed);

        s.Ai.Throw = null;
        s.Ai.Response = "Sorry, I can't read that.";
        var garbled = Analysis(await controller.Analyze(s.Estimate.Id, null, false, CancellationToken.None));
        Assert.Equal(DocumentAnalysisStatus.Failed, garbled.Status);
        Assert.Contains("could not be used", garbled.ErrorMessage);
    }

    [Fact]
    public async Task UnreadablePdf_FailsWithoutCallingTheAi()
    {
        using var context = TestDb.Create();
        var s = Build(context, content: "%PDF-1.4 not really a pdf"u8.ToArray());

        var analysis = Analysis(await Controller(s, Adjuster(s)).Analyze(s.Estimate.Id, null, false, CancellationToken.None));

        Assert.Equal(DocumentAnalysisStatus.Failed, analysis.Status);
        Assert.Contains("no readable text", analysis.ErrorMessage);
        Assert.Empty(s.Ai.Prompts);
    }

    [Fact]
    public async Task PhotographedEstimate_IsSentAsAnImage()
    {
        using var context = TestDb.Create();
        var s = Build(context, fileName: "estimate-photo.jpg", content: new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3 });

        var analysis = Analysis(await Controller(s, Adjuster(s)).Analyze(s.Estimate.Id, null, false, CancellationToken.None));

        Assert.Equal(DocumentAnalysisStatus.Completed, analysis.Status);
        var image = Assert.Single(Assert.Single(s.Ai.Images)!);
        Assert.StartsWith("data:image/jpeg;base64,", image);
    }

    [Fact]
    public async Task Analysis_IsLimitedToRepairEstimates_OnUnderReviewClaims_ForTheAssignedAdjuster()
    {
        using var photoContext = TestDb.Create();
        var photo = Build(photoContext, type: ClaimDocumentType.DamagePhoto);
        Assert.Contains("Only repair estimates", Error(await Controller(photo, Adjuster(photo)).Analyze(photo.Estimate.Id, null, false, CancellationToken.None)));

        using var pausedContext = TestDb.Create();
        var paused = Build(pausedContext, status: ClaimStatus.MoreInfoRequired);
        Assert.Contains("Under Review", Error(await Controller(paused, Adjuster(paused)).Analyze(paused.Estimate.Id, null, false, CancellationToken.None)));

        using var context = TestDb.Create();
        var s = Build(context);
        Assert.Contains("not an available AI", Error(await Controller(s, Adjuster(s)).Analyze(s.Estimate.Id, "Other", false, CancellationToken.None)));

        var other = Controller(s, TestPrincipal.ForEmployee(999, "Adjuster"));
        Assert.Equal(StatusCodes.Status403Forbidden, Assert.IsType<ObjectResult>(await other.Analyze(s.Estimate.Id, null, false, CancellationToken.None)).StatusCode);
        Assert.Equal(StatusCodes.Status403Forbidden, Assert.IsType<ObjectResult>(await other.GetForDocument(s.Estimate.Id)).StatusCode);

        var customer = Controller(s, TestPrincipal.ForCustomer(s.Seed.CustomerA.Id));
        Assert.Equal(StatusCodes.Status403Forbidden, Assert.IsType<ObjectResult>(await customer.GetForClaim(s.Claim.Id)).StatusCode);

        var admin = Controller(s, TestPrincipal.ForEmployee(998, "Admin"));
        Assert.IsType<OkObjectResult>(await admin.GetForClaim(s.Claim.Id));
        Assert.Equal(StatusCodes.Status403Forbidden, Assert.IsType<ObjectResult>(await admin.Analyze(s.Estimate.Id, null, false, CancellationToken.None)).StatusCode);

        Assert.Empty(s.Ai.Prompts);
    }

    [Fact]
    public async Task ConfirmedLines_ReachTheEvaluation_AsNeedsReview_Once()
    {
        using var context = TestDb.Create();
        var s = Build(context);
        var controller = Controller(s, Adjuster(s));
        var analysis = Analysis(await controller.Analyze(s.Estimate.Id, null, false, CancellationToken.None));

        Assert.Contains("Confirm the estimate", Error(await controller.ApplyToEvaluation(analysis.Id, null)));

        s.Estimate.ReviewStatus = DocumentReviewStatus.PendingReview;
        context.SaveChanges();
        Analysis(await controller.Review(analysis.Id, new ReviewAnalysisRequest(AnalysisReviewOutcome.Confirmed, null)));
        // Confirming the check is also the review of the estimate document.
        Assert.Equal(DocumentReviewStatus.Reviewed, context.ClaimDocuments.Single(d => d.Id == s.Estimate.Id).ReviewStatus);
        Assert.Single(context.ActivityLogs, a => a.Action == ActivityAction.DocumentReviewed && a.NewState == "Reviewed");
        var evaluation =Assert.IsType<ClaimEvaluationResult>(Assert.IsType<OkObjectResult>(await controller.ApplyToEvaluation(analysis.Id, null)).Value);

        var lines = Assert.Single(evaluation.Evaluations).Lines;
        Assert.Equal(4, lines.Count);
        Assert.All(lines, l => Assert.Equal(EvaluationLineStatus.NeedsReview, l.Status));
        Assert.All(context.EvaluationLineItems, l => Assert.Equal(analysis.Id, l.SourceDocumentAnalysisId));
        Assert.All(context.EvaluationLineItems, l => Assert.Equal(s.Estimate.Id, l.SourceClaimDocumentId));
        var glass = lines.Single(l => l.Description == "Windshield");
        Assert.Equal(1500m, glass.BenchmarkAmount); // Standard glass benchmark, snapshotted as usual
        Assert.Equal(BenchmarkCheck.Over, glass.BenchmarkCheck);
        Assert.Equal(BenchmarkCheck.NoBenchmark, lines.Single(l => l.Description == "Oil change").BenchmarkCheck);
        Assert.Single(context.ActivityLogs, a => a.Action == ActivityAction.AiFindingsAppliedToEvaluation);

        Assert.Contains("already added", Error(await controller.ApplyToEvaluation(analysis.Id, null)));
    }

    [Fact]
    public async Task AcceptSuggested_SupportsLinesWithABenchmark_AndLeavesTheRestForTheAdjuster()
    {
        using var context = TestDb.Create();
        var s = Build(context);
        var controller = Controller(s, Adjuster(s));
        var analysis = Analysis(await controller.Analyze(s.Estimate.Id, null, false, CancellationToken.None));
        await controller.Review(analysis.Id, new ReviewAnalysisRequest(AnalysisReviewOutcome.Confirmed, null));
        await controller.ApplyToEvaluation(analysis.Id, null);

        var claims = TestClaimsController.Build(context, Adjuster(s));
        var result = Assert.IsType<ClaimEvaluationResult>(Assert.IsType<OkObjectResult>(await claims.AcceptSuggestedLines(s.Claim.Id)).Value);

        var lines = Assert.Single(result.Evaluations).Lines;
        Assert.Equal(EvaluationLineStatus.NeedsReview, lines.Single(l => l.Description == "Oil change").Status);
        Assert.All(lines.Where(l => l.Description != "Oil change"), l => Assert.Equal(EvaluationLineStatus.Supported, l.Status));
        Assert.Equal(1500m, lines.Single(l => l.Description == "Windshield").SupportedAmount); // capped at the benchmark
        Assert.Equal(1200m + 1500m + 350m, result.Evaluations[0].SupportedLossAmount);

        Assert.IsType<BadRequestObjectResult>(await claims.AcceptSuggestedLines(s.Claim.Id)); // nothing left with a benchmark
    }
}

// The AI's JSON is untrusted: values are coerced carefully and problems become warnings.
public class EstimateExtractionParserTests
{
    [Fact]
    public void Parse_CoercesAmounts_MapsCategories_AndWarnsAboutProblems()
    {
        var extraction = EstimateExtractionParser.Parse("""
            {"vin":"ABC","vehicleYear":"1800","total":1000,
             "lines":[{"description":"Paint","category":"Paint Refinish","amount":"$600.00"},
                      {"description":"Glass","category":"glass","amount":300},
                      {"description":"Bad","category":"Glass","amount":-5},
                      {"description":"  ","amount":10},
                      {"description":"Strange","category":"Wheels","amount":50}]}
            """)!;

        Assert.Equal(3, extraction.Lines.Count);
        Assert.Equal(RepairCategory.PaintRefinish, extraction.Lines[0].Category);
        Assert.Equal(600m, extraction.Lines[0].Amount);
        Assert.Equal(RepairCategory.Glass, extraction.Lines[1].Category);
        Assert.Null(extraction.Lines[2].Category);
        Assert.Null(extraction.VehicleYear);
        Assert.Contains(extraction.Warnings, w => w.Contains("left out"));
        Assert.Contains(extraction.Warnings, w => w.Contains("add up to 950.00"));
    }

    [Fact]
    public void Parse_KeepsTheFinishedLines_WhenTheAnswerWasCutOffAfterThem()
    {
        // Real failure seen with Qwen3-VL: correct fields and lines, then invented extra keys until cut off.
        var extraction = EstimateExtractionParser.Parse("""
            {"vin":"4JGCS25E6SB000006","total":6100,
             "lines":[{"description":"Door panel repair [keyed]","category":"BodyExterior","amount":2200},
                      {"description":"Oil change","category":"Other","amount":150}]
             ,"notes":"Customer requested", "phone": "(555) 010-3890", "estimatedCompletion": nu
            """)!;

        Assert.Equal("4JGCS25E6SB000006", extraction.Vin);
        Assert.Equal(2, extraction.Lines.Count);
        Assert.Equal("Door panel repair [keyed]", extraction.Lines[0].Description);
        Assert.Contains(extraction.Warnings, w => w.Contains("cut off"));
        Assert.Null(EstimateExtractionParser.Parse("""{"vin":"X","lines":[{"description":"A","amount":1"""));
    }

    [Fact]
    public void Parse_DropsTotalAndTaxRowsListedAsLines()
    {
        // Real answer seen on the CL12 estimate: the Total row came back as a fourth line.
        var extraction = EstimateExtractionParser.Parse("""
            {"total":3900,"lines":[{"description":"Front bumper cover","category":"BodyExterior","amount":2100},
                                   {"description":"Headlamp assembly","category":"Lighting","amount":950},
                                   {"description":"Refinish front bumper","category":"PaintRefinish","amount":850},
                                   {"description":"Subtotal","category":null,"amount":3900},
                                   {"description":"Total:","category":null,"amount":3900}]}
            """)!;

        Assert.Equal(3, extraction.Lines.Count);
        Assert.Empty(extraction.Warnings);
    }

    [Fact]
    public void Parse_RejectsNonJsonAndNonObjects()
    {
        Assert.Null(EstimateExtractionParser.Parse("not json"));
        Assert.Null(EstimateExtractionParser.Parse("[1,2,3]"));
        Assert.Contains("No repair lines", EstimateExtractionParser.Parse("{}")!.Warnings.Single());
    }
}
