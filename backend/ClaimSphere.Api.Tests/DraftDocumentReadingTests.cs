using ClaimSphere.Api.Controllers;
using ClaimSphere.Api.Data;
using ClaimSphere.Api.Models;
using ClaimSphere.Api.Services;
using ClaimSphere.Api.Services.Ai;
using ClaimSphere.Api.Services.Intake;
using ClaimSphere.Api.Tests.Helpers;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace ClaimSphere.Api.Tests;

// Smart intake, slice 1a: the AI (fake here, so no network or credit) reads a customer's uploaded
// police report or estimate while the claim is still a draft. ClaimSphere validates the answer,
// only the draft's owner can trigger it, results are reused, and a daily limit caps the cost.
// Real sample PDFs are used, so text extraction runs for real.
public class DraftDocumentReadingTests : IDisposable
{
    private readonly string _storageRoot = Path.Combine(Path.GetTempPath(), "claimsphere-draftread-" + Guid.NewGuid());
    private readonly LocalFileStorage _storage;

    public DraftDocumentReadingTests()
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

    private const string PoliceReading = """
        {"reportNumber":"MCPD-26-20412","date":"10/02/2026","time":"5:20 PM","locationText":"Route 1 & Plainfield Ave, Edison, NJ 08817",
         "street":"Route 1 & Plainfield Ave","city":"Edison","state":"nj","zip":"08817-1234","crashType":"Rear-end",
         "driverName":"Ann Test","vin":"TESTVINA000000001","plate":"NJ-CM2401","otherParty":"Driver of a 2019 Ford Escape",
         "otherInsurer":"Garden State Mutual","injuries":"no","injuryDetails":null,"otherPropertyDamaged":false,
         "otherPropertyDetails":null,"towed":false,"narrative":"Vehicle 2 struck Vehicle 1 from behind.","officer":"Ofc. M. Brennan #2204"}
        """;

    private const string EstimateReading = """
        {"shopName":"Bayside Auto Body","estimateNumber":"E-24410","estimateDate":"2026-10-04","customerName":"Ann Test",
         "claimNumber":null,"policyNumber":"POL-TEST-A","vin":"TESTVINA000000001","plate":"NJ-CM2401","vehicleYear":2024,
         "vehicleMake":"Toyota","vehicleModel":"Camry","dateOfLoss":"2026-10-02","typeOfLoss":"Collision - rear-ended",
         "pointOfImpact":"Rear","total":1640,
         "lines":[{"description":"Rear bumper cover repair","category":"BodyExterior","amount":690},
                  {"description":"Refinish rear bumper","category":"PaintRefinish","amount":560},
                  {"description":"Rear parking sensor, right","category":"CalibrationElectronics","amount":390}]}
        """;

    internal static string Sample(string file, string folder = "intake/1-jordan-rear-end-complete")
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var path = Path.Combine(dir.FullName, "sample-documents", folder, file);
            if (File.Exists(path))
            {
                return path;
            }
        }

        throw new FileNotFoundException($"Sample document {file} not found.");
    }

    private ClaimDraftDocument AddDocument(ApplicationDbContext context, ClaimDraft draft, ClaimDocumentType type, string sampleFile,
        string? fileName = null, string folder = "intake/1-jordan-rear-end-complete")
    {
        var storagePath = $"uploads/drafts/{draft.Id}/{Guid.NewGuid()}{Path.GetExtension(sampleFile)}";
        using (var bytes = new MemoryStream(File.ReadAllBytes(Sample(sampleFile, folder))))
        {
            _storage.SaveAsync(bytes, storagePath).GetAwaiter().GetResult();
        }

        var document = new ClaimDraftDocument
        {
            ClaimDraftId = draft.Id, DocumentType = type, FileName = fileName ?? sampleFile, StoragePath = storagePath,
        };
        context.ClaimDraftDocuments.Add(document);
        context.SaveChanges();
        return document;
    }

    private static ClaimDraft AddDraft(ApplicationDbContext context, Customer customer)
    {
        var draft = new ClaimDraft { CustomerId = customer.Id };
        context.ClaimDrafts.Add(draft);
        context.SaveChanges();
        return draft;
    }

    // Layout rules are off by default here: most tests exercise the AI path on real sample PDFs.
    private static IOptions<AiOptions> Options(int dailyLimit = 20, bool layoutRules = false) => Microsoft.Extensions.Options.Options.Create(new AiOptions
    {
        DefaultProvider = "TestAi",
        UseLayoutRules = layoutRules,
        MaxDocumentReadsPerCustomerPerDay = dailyLimit,
        Providers =
        {
            ["TestAi"] = new AiProviderOptions
            {
                DisplayName = "Test AI", BaseUrl = "http://test-ai", RequiresToken = false,
                Models = { [AiTasks.ClaimSummary] = "text-model", [AiTasks.DocumentReading] = "vision-model" },
            },
        },
    });

    private sealed class FakeGeocoder : IReverseGeocoder
    {
        public List<(double Lat, double Lon)> Calls { get; } = new();

        public Task<AddressSuggestion?> ReverseAsync(double latitude, double longitude, CancellationToken cancellationToken = default)
        {
            Calls.Add((latitude, longitude));
            return Task.FromResult<AddressSuggestion?>(new AddressSuggestion("Oak Tree Rd, Edison, New Jersey, 08820", "Oak Tree Rd", "Edison", "New Jersey", "08820"));
        }
    }

    private ClaimDraftsController Controller(ApplicationDbContext context, int customerId, FakeAiTextService ai, int dailyLimit = 20,
        IReverseGeocoder? geocoder = null, bool layoutRules = false, IEstimateReader? estimates = null)
    {
        var options = Options(dailyLimit, layoutRules);
        var httpContext = new DefaultHttpContext { User = TestPrincipal.ForCustomer(customerId) };
        var activityLogger = new ActivityLogger(context, new HttpContextAccessor { HttpContext = httpContext });
        var reader = new DraftDocumentReader(context, _storage, new AiProviderRegistry(options), ai, options,
            NullLogger<DraftDocumentReader>.Instance, geocoder, estimates);
        return new ClaimDraftsController(context, _storage, new ClaimCreationService(context, new AssignmentService(context), activityLogger, new TestNumberGenerator()), reader, new IntakeDraftService(context))
        {
            ControllerContext = new ControllerContext { HttpContext = httpContext },
        };
    }

    private static DraftDocumentReadingDto Reading(IActionResult result) =>
        Assert.IsType<DraftDocumentReadingDto>(Assert.IsType<OkObjectResult>(result).Value);

    [Fact]
    public async Task PoliceReport_IsReadAndNormalised()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var draft = AddDraft(context, seed.CustomerA);
        var report = AddDocument(context, draft, ClaimDocumentType.PoliceReport, "camry-police-report.pdf");
        var ai = new FakeAiTextService { Response = PoliceReading };

        var reading = Reading(await Controller(context, seed.CustomerA.Id, ai).ReadDocument(draft.Id, report.Id, default));

        Assert.Equal(DocumentAnalysisStatus.Completed, reading.Status);
        Assert.Null(reading.Estimate);
        var police = Assert.IsType<PoliceReportExtraction>(reading.PoliceReport);
        Assert.Equal("MCPD-26-20412", police.ReportNumber);
        Assert.Equal("2026-10-02", police.Date);
        Assert.Equal("17:20", police.Time);
        Assert.Equal("NJ", police.State);
        Assert.Equal("08817", police.Zip);
        Assert.Equal("Edison", police.City);
        Assert.False(police.Injuries);
        Assert.False(police.Towed);
        Assert.Empty(police.Warnings);

        // The PDF's own text was sent (not a picture), with the document-reading model.
        Assert.Contains("MCPD-26-20412", Assert.Single(ai.Prompts));
        Assert.Equal("vision-model", Assert.Single(ai.Models));
        Assert.Null(ai.Images.Single());

        var stored = context.ClaimDraftDocuments.Single(d => d.Id == report.Id);
        Assert.Equal(PoliceReportPrompt.Version, stored.ReadPromptVersion);
        Assert.Equal("TestAi", stored.ReadProvider);
        Assert.NotNull(stored.FileHash);
        Assert.Equal(1, context.AiUsageRecords.Count(r => r.CustomerId == seed.CustomerA.Id));
    }

    [Fact]
    public async Task Estimate_IsReadWithLossDetails()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var draft = AddDraft(context, seed.CustomerA);
        var estimate = AddDocument(context, draft, ClaimDocumentType.RepairEstimate, "camry-repair-estimate.pdf");
        var ai = new FakeAiTextService { Response = EstimateReading };

        var reading = Reading(await Controller(context, seed.CustomerA.Id, ai).ReadDocument(draft.Id, estimate.Id, default));

        var extraction = Assert.IsType<RepairEstimateExtraction>(reading.Estimate);
        Assert.Equal("2026-10-02", extraction.DateOfLoss);
        Assert.Equal("Collision - rear-ended", extraction.TypeOfLoss);
        Assert.Equal("Rear", extraction.PointOfImpact);
        Assert.Equal("NJ-CM2401", extraction.Plate);
        Assert.Equal(1640m, extraction.Total);
        Assert.Equal(3, extraction.Lines.Count);
        Assert.Equal(DocumentAnalysisService.PromptVersion, context.ClaimDraftDocuments.Single().ReadPromptVersion);
        Assert.Contains("DATE OF LOSS", Assert.Single(ai.Prompts), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task KnownLayout_IsReadByRules_WithoutCallingTheAi()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var draft = AddDraft(context, seed.CustomerA);
        var report = AddDocument(context, draft, ClaimDocumentType.PoliceReport, "camry-police-report.pdf");
        var estimate = AddDocument(context, draft, ClaimDocumentType.RepairEstimate, "camry-repair-estimate.pdf");
        var ai = new FakeAiTextService { Response = PoliceReading };
        var controller = Controller(context, seed.CustomerA.Id, ai, layoutRules: true);

        var police = Reading(await controller.ReadDocument(draft.Id, report.Id, default));
        var repair = Reading(await controller.ReadDocument(draft.Id, estimate.Id, default));

        Assert.Equal(("MCPD-26-20412", "08817"), (police.PoliceReport!.ReportNumber, police.PoliceReport.Zip));
        Assert.Equal(1640m, repair.Estimate!.Total);
        Assert.Empty(ai.Prompts);
        Assert.Empty(context.AiUsageRecords);
        Assert.All(context.ClaimDraftDocuments, d => Assert.Equal(LayoutReading.Provider, d.ReadProvider));
    }

    // Stage 14: a customer's estimate with the Python reader switched on. When Python reads it, its answer is used;
    // when Python is down, the C# reader reads the same layout and the customer notices nothing.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task KnownLayout_WithThePythonReader_IsReadWhetherOrNotPythonIsUp(bool pythonUp)
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var draft = AddDraft(context, seed.CustomerA);
        var estimate = AddDocument(context, draft, ClaimDocumentType.RepairEstimate, "camry-repair-estimate.pdf");
        var ai = new FakeAiTextService { Response = EstimateReading };
        var python = pythonUp
            ? new EstimateReaderTests.FakePython(_ => EstimateReaderTests.FakePython.Json(System.Net.HttpStatusCode.OK,
                new { method = "layout", extraction = System.Text.Json.JsonSerializer.Deserialize<System.Text.Json.JsonElement>(EstimateReading) }))
            : EstimateReaderTests.FakePython.Down();
        var controller = Controller(context, seed.CustomerA.Id, ai, layoutRules: true, estimates: EstimateReaderTests.Switch(python, ai));

        var repair = Reading(await controller.ReadDocument(draft.Id, estimate.Id, default));

        Assert.Single(python.Calls);
        Assert.Equal(1640m, repair.Estimate!.Total);
        Assert.Equal(3, repair.Estimate.Lines.Count);
        Assert.Empty(ai.Prompts);
        Assert.Empty(context.AiUsageRecords);
        Assert.Equal(LayoutReading.Provider, context.ClaimDraftDocuments.Single().ReadProvider);
    }

    [Fact]
    public async Task KnownLayout_IsReadEvenWithNoAiConfigured()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var draft = AddDraft(context, seed.CustomerA);
        var report = AddDocument(context, draft, ClaimDocumentType.PoliceReport, "camry-police-report.pdf");
        var options = Microsoft.Extensions.Options.Options.Create(new AiOptions());
        var httpContext = new DefaultHttpContext { User = TestPrincipal.ForCustomer(seed.CustomerA.Id) };
        var reader = new DraftDocumentReader(context, _storage, new AiProviderRegistry(options), new FakeAiTextService(), options,
            NullLogger<DraftDocumentReader>.Instance);
        var controller = new ClaimDraftsController(context, _storage,
            new ClaimCreationService(context, new AssignmentService(context), new ActivityLogger(context, new HttpContextAccessor { HttpContext = httpContext }), new TestNumberGenerator()),
            reader, new IntakeDraftService(context))
        {
            ControllerContext = new ControllerContext { HttpContext = httpContext },
        };

        var reading = Reading(await controller.ReadDocument(draft.Id, report.Id, default));

        Assert.Equal(DocumentAnalysisStatus.Completed, reading.Status);
        Assert.Equal("MCPD-26-20412", reading.PoliceReport!.ReportNumber);
    }

    [Fact]
    public async Task ReadingTwice_ReusesTheResult()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var draft = AddDraft(context, seed.CustomerA);
        var report = AddDocument(context, draft, ClaimDocumentType.PoliceReport, "camry-police-report.pdf");
        var ai = new FakeAiTextService { Response = PoliceReading };
        var controller = Controller(context, seed.CustomerA.Id, ai);

        await controller.ReadDocument(draft.Id, report.Id, default);
        var again = Reading(await controller.ReadDocument(draft.Id, report.Id, default));

        Assert.Equal("MCPD-26-20412", again.PoliceReport!.ReportNumber);
        Assert.Single(ai.Prompts);
        Assert.Equal(1, context.AiUsageRecords.Count());
    }

    [Fact]
    public async Task SameFileUploadedAgain_ReusesTheEarlierReading()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var draft = AddDraft(context, seed.CustomerA);
        var first = AddDocument(context, draft, ClaimDocumentType.PoliceReport, "camry-police-report.pdf");
        var second = AddDocument(context, draft, ClaimDocumentType.PoliceReport, "camry-police-report.pdf", "report-again.pdf");
        var ai = new FakeAiTextService { Response = PoliceReading };
        var controller = Controller(context, seed.CustomerA.Id, ai);

        await controller.ReadDocument(draft.Id, first.Id, default);
        var reading = Reading(await controller.ReadDocument(draft.Id, second.Id, default));

        Assert.Equal(DocumentAnalysisStatus.Completed, reading.Status);
        Assert.Equal("17:20", reading.PoliceReport!.Time);
        Assert.Single(ai.Prompts);
    }

    [Fact]
    public async Task DailyLimit_StopsFurtherReadsWith429()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var draft = AddDraft(context, seed.CustomerA);
        var report = AddDocument(context, draft, ClaimDocumentType.PoliceReport, "camry-police-report.pdf");
        var estimate = AddDocument(context, draft, ClaimDocumentType.RepairEstimate, "camry-repair-estimate.pdf");
        var ai = new FakeAiTextService { Response = PoliceReading };
        var controller = Controller(context, seed.CustomerA.Id, ai, dailyLimit: 1);

        Reading(await controller.ReadDocument(draft.Id, report.Id, default));
        var blocked = Assert.IsType<ObjectResult>(await controller.ReadDocument(draft.Id, estimate.Id, default));

        Assert.Equal(StatusCodes.Status429TooManyRequests, blocked.StatusCode);
        Assert.Single(ai.Prompts);
    }

    [Fact]
    public async Task DailyLimit_StillCountsReadsOfDeletedDocuments()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var draft = AddDraft(context, seed.CustomerA);
        var report = AddDocument(context, draft, ClaimDocumentType.PoliceReport, "camry-police-report.pdf");
        var ai = new FakeAiTextService { Response = PoliceReading };
        var controller = Controller(context, seed.CustomerA.Id, ai, dailyLimit: 1);

        Reading(await controller.ReadDocument(draft.Id, report.Id, default));
        await controller.DeleteDocument(draft.Id, report.Id);
        var estimate = AddDocument(context, draft, ClaimDocumentType.RepairEstimate, "camry-repair-estimate.pdf");

        var blocked = Assert.IsType<ObjectResult>(await controller.ReadDocument(draft.Id, estimate.Id, default));
        Assert.Equal(StatusCodes.Status429TooManyRequests, blocked.StatusCode);
    }

    [Fact]
    public async Task AnotherCustomersDraft_IsForbidden()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var draft = AddDraft(context, seed.CustomerA);
        var report = AddDocument(context, draft, ClaimDocumentType.PoliceReport, "camry-police-report.pdf");
        var ai = new FakeAiTextService { Response = PoliceReading };

        var result = await Controller(context, seed.CustomerB.Id, ai).ReadDocument(draft.Id, report.Id, default);

        Assert.Equal(StatusCodes.Status403Forbidden, Assert.IsType<ObjectResult>(result).StatusCode);
        Assert.Empty(ai.Prompts);
        Assert.Null(context.ClaimDraftDocuments.Single().ReadStatus);
    }

    [Fact]
    public async Task DocumentFromAnotherDraft_IsNotFound()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var draft = AddDraft(context, seed.CustomerA);
        var otherDraft = AddDraft(context, seed.CustomerB);
        var report = AddDocument(context, otherDraft, ClaimDocumentType.PoliceReport, "camry-police-report.pdf");

        var result = await Controller(context, seed.CustomerA.Id, new FakeAiTextService()).ReadDocument(draft.Id, report.Id, default);

        Assert.IsType<NotFoundResult>(result);
    }

    private const string PhotoReading = """{"showsVehicleDamage":true,"damagedArea":"rear","damageDescription":"dented rear bumper","plate":null}""";

    [Fact]
    public async Task Photo_IsReadWithItsCameraDataAndWhatTheAiSees()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var draft = AddDraft(context, seed.CustomerA);
        var photo = AddDocument(context, draft, ClaimDocumentType.DamagePhoto, "IMG_4821.jpg", folder: "intake/5-priya-photos-only");
        var ai = new FakeAiTextService { Response = PhotoReading };
        var geocoder = new FakeGeocoder();

        var reading = Reading(await Controller(context, seed.CustomerA.Id, ai, geocoder: geocoder).ReadDocument(draft.Id, photo.Id, default));

        Assert.Equal(DocumentAnalysisStatus.Completed, reading.Status);
        var p = Assert.IsType<PhotoExtraction>(reading.Photo);
        Assert.True(p.ShowsVehicleDamage);
        Assert.Equal("Rear", p.DamagedArea);
        Assert.Null(p.Plate);
        Assert.Equal("2026-10-05T18:10", p.TakenAt);
        Assert.Equal(40.5531, p.Latitude!.Value, 3);
        Assert.Equal(-74.3599, p.Longitude!.Value, 3);
        Assert.Equal(("Oak Tree Rd", "Edison", "NJ", "08820"), (p.PlaceStreet, p.PlaceCity, p.PlaceState, p.PlaceZip));
        Assert.Empty(p.Warnings);
        Assert.Single(geocoder.Calls);
        Assert.StartsWith("data:image/jpeg;base64,", Assert.Single(ai.Images)!.Single());
        Assert.Equal(PhotoPrompt.Version, context.ClaimDraftDocuments.Single().ReadPromptVersion);
    }

    [Fact]
    public async Task Photo_WhenTheAiIsDown_StillKeepsTheCameraData()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var draft = AddDraft(context, seed.CustomerA);
        var photo = AddDocument(context, draft, ClaimDocumentType.DamagePhoto, "IMG_4821.jpg", folder: "intake/5-priya-photos-only");
        var ai = new FakeAiTextService { Throw = new AiUnavailableException("timeout") };

        var reading = Reading(await Controller(context, seed.CustomerA.Id, ai).ReadDocument(draft.Id, photo.Id, default));

        Assert.Equal(DocumentAnalysisStatus.Completed, reading.Status);
        Assert.Null(reading.Photo!.DamagedArea);
        Assert.Equal("2026-10-05T18:10", reading.Photo.TakenAt);
        Assert.Contains("The damage in this photo couldn't be read.", reading.Photo.Warnings);
    }

    [Fact]
    public async Task Photo_WithoutCameraDataOrAReading_Fails()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var draft = AddDraft(context, seed.CustomerA);
        var photo = AddDocument(context, draft, ClaimDocumentType.DamagePhoto, "damage-photo-1.jpg", folder: "CL01/attached");
        var ai = new FakeAiTextService { Response = "not json" };

        var reading = Reading(await Controller(context, seed.CustomerA.Id, ai).ReadDocument(draft.Id, photo.Id, default));

        Assert.Equal(DocumentAnalysisStatus.Failed, reading.Status);
        Assert.StartsWith("We couldn't read this photo.", reading.Error);
    }

    [Fact]
    public async Task Photo_ThatIsAPdf_IsRefusedWithoutAnAiCall()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var draft = AddDraft(context, seed.CustomerA);
        var photo = AddDocument(context, draft, ClaimDocumentType.DamagePhoto, "camry-police-report.pdf");
        var ai = new FakeAiTextService { Response = PhotoReading };

        var reading = Reading(await Controller(context, seed.CustomerA.Id, ai).ReadDocument(draft.Id, photo.Id, default));

        Assert.Equal("Damage photos must be JPG or PNG images.", reading.Error);
        Assert.Empty(ai.Prompts);
        Assert.Empty(context.AiUsageRecords);
    }

    [Fact]
    public void CameraData_IsReadFromAJpeg_AndMissingOrBrokenDataIsNull()
    {
        var jpeg = File.ReadAllBytes(Sample("camry-rear.jpg"));
        var metadata = Assert.IsType<PhotoMetadata>(PhotoMetadataReader.Read(jpeg));
        Assert.Equal(new DateTime(2026, 10, 2, 17, 35, 0), metadata.TakenAt);
        Assert.Equal(40.5136, metadata.Latitude!.Value, 3);
        Assert.Equal(-74.3735, metadata.Longitude!.Value, 3);

        Assert.Null(PhotoMetadataReader.Read(File.ReadAllBytes(Sample("damage-photo-1.jpg", "CL01/attached"))));
        Assert.Null(PhotoMetadataReader.Read(jpeg[..60])); // cut inside the EXIF block
        Assert.Null(PhotoMetadataReader.Read(new byte[] { 0xFF, 0xD8, 0xFF, 0xE1, 0x00, 0x10, 1, 2, 3 }));
        Assert.Null(PhotoMetadataReader.Read("%PDF-1.7"u8.ToArray()));
    }

    [Fact]
    public async Task UnusableAnswer_FailsWithACustomerSafeMessage()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var draft = AddDraft(context, seed.CustomerA);
        var report = AddDocument(context, draft, ClaimDocumentType.PoliceReport, "camry-police-report.pdf");
        var ai = new FakeAiTextService { Response = """{"note":"I could not find a report"}""" };

        var reading = Reading(await Controller(context, seed.CustomerA.Id, ai).ReadDocument(draft.Id, report.Id, default));

        Assert.Equal(DocumentAnalysisStatus.Failed, reading.Status);
        Assert.Null(reading.PoliceReport);
        Assert.Equal("We couldn't read this police report. Please fill in the details yourself.", reading.Error);
    }

    [Fact]
    public async Task AiUnavailable_FailsAndCountsTowardTheLimit()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var draft = AddDraft(context, seed.CustomerA);
        var report = AddDocument(context, draft, ClaimDocumentType.PoliceReport, "camry-police-report.pdf");
        var ai = new FakeAiTextService { Throw = new AiUnavailableException("timeout") };

        var reading = Reading(await Controller(context, seed.CustomerA.Id, ai).ReadDocument(draft.Id, report.Id, default));

        Assert.Equal(DocumentAnalysisStatus.Failed, reading.Status);
        Assert.DoesNotContain("timeout", reading.Error);
        Assert.Equal(1, context.AiUsageRecords.Count());
    }

    [Fact]
    public async Task NoAiConfigured_IsABadRequest()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var draft = AddDraft(context, seed.CustomerA);
        var report = AddDocument(context, draft, ClaimDocumentType.PoliceReport, "camry-police-report.pdf");
        var options = Microsoft.Extensions.Options.Options.Create(new AiOptions { UseLayoutRules = false });
        var httpContext = new DefaultHttpContext { User = TestPrincipal.ForCustomer(seed.CustomerA.Id) };
        var reader = new DraftDocumentReader(context, _storage, new AiProviderRegistry(options), new FakeAiTextService(), options,
            NullLogger<DraftDocumentReader>.Instance);
        var controller = new ClaimDraftsController(context, _storage,
            new ClaimCreationService(context, new AssignmentService(context), new ActivityLogger(context, new HttpContextAccessor { HttpContext = httpContext }), new TestNumberGenerator()), reader, new IntakeDraftService(context))
        {
            ControllerContext = new ControllerContext { HttpContext = httpContext },
        };

        Assert.IsType<BadRequestObjectResult>(await controller.ReadDocument(draft.Id, report.Id, default));
    }

    // Parser: the model's answer is untrusted input.

    [Fact]
    public void Parser_DropsUnreadableValuesWithWarnings()
    {
        var parsed = PoliceReportParser.Parse("""
            {"reportNumber":"R-1","date":"sometime last week","time":"25:99","state":"New Jersey","zip":"8817",
             "locationText":"I-287 near Exit 10","injuries":"maybe","towed":"yes","narrative":"Struck the guardrail."}
            """);

        Assert.NotNull(parsed);
        Assert.Null(parsed!.Date);
        Assert.Null(parsed.Time);
        Assert.Null(parsed.State);
        Assert.Null(parsed.Zip);
        Assert.Null(parsed.Injuries);
        Assert.True(parsed.Towed);
        Assert.Equal(4, parsed.Warnings.Count);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("""{"officer":"Ofc. X","crashType":"Rear-end"}""")]
    public void Parser_RejectsAnswersThatAreNotACrashReport(string answer)
    {
        Assert.Null(PoliceReportParser.Parse(answer));
    }

    [Fact]
    public void EstimateParser_DropsAnUnreadableDateOfLoss()
    {
        var parsed = EstimateExtractionParser.Parse("""
            {"dateOfLoss":"the day of the storm","typeOfLoss":"Hail","lines":[{"description":"Hood","category":"BodyExterior","amount":100}]}
            """);

        Assert.NotNull(parsed);
        Assert.Null(parsed!.DateOfLoss);
        Assert.Equal("Hail", parsed.TypeOfLoss);
        Assert.Contains("The date of loss could not be read.", parsed.Warnings);
    }
}
