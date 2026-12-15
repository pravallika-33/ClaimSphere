using ClaimSphere.Api.Controllers;
using ClaimSphere.Api.Data;
using ClaimSphere.Api.Models;
using ClaimSphere.Api.Services;
using ClaimSphere.Api.Services.Ai;
using ClaimSphere.Api.Services.Intake;
using ClaimSphere.Api.Tests.Helpers;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Xunit;
using Claim = ClaimSphere.Api.Models.Claim;

namespace ClaimSphere.Api.Tests;

// Smart intake, slice 1c-1: a document the customer will send later no longer holds the claim
// back. The claim is assigned now, the document gets a due date, approval waits until it arrives
// or the adjuster waives it with a reason. Applies to both the form and document intake.
public class PendingDocumentsTests : IDisposable
{
    private readonly string _storageRoot = Path.Combine(Path.GetTempPath(), "claimsphere-pending-" + Guid.NewGuid());
    private readonly LocalFileStorage _storage;

    public PendingDocumentsTests()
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

    private static CreateClaimRequest FormRequest(TestSeed seed, PoliceReportStatus police = PoliceReportStatus.Pending, decimal? amount = 2000m) =>
        new(seed.PolicyA.Id, IncidentType.CollisionWithVehicleOrObject, "Collision with Vehicle or Object", "Rear-ended at a light.",
            new DateOnly(2026, 9, 1), new TimeOnly(10, 0), "123 Test St, Edison, NJ 08817", amount, police, OwnVehicleDamaged: true);

    private static Claim Created(ApplicationDbContext context, IActionResult result) => TestResults.CreatedClaim(context, result);

    private static Claim UnderReviewClaim(ApplicationDbContext context, TestSeed seed, ClaimStatus status = ClaimStatus.UnderReview)
    {
        var claim = new Claim
        {
            Auto = new AutoClaimDetails { Vehicle = seed.VehicleA, OwnVehicleDamaged = true },
            ClaimNumber = "CLM-PENDING", Policy = seed.PolicyA, Customer = seed.CustomerA, Department = seed.Department,
            AssignedEmployee = status == ClaimStatus.WaitingForDocuments ? null : seed.Adjuster,
            IncidentType = IncidentType.CollisionWithVehicleOrObject, IncidentTypeLabel = "Collision", IncidentDescription = "Test",
            IncidentDate = new DateOnly(2026, 9, 1), IncidentTime = new TimeOnly(9, 0), IncidentLocation = "123 Test St",
            EstimatedLossAmount = 2000m, PoliceReportStatus = PoliceReportStatus.Pending, Status = status, Severity = ClaimSeverity.Low,
        };
        claim.PendingDocuments.Add(new ClaimPendingDocument
        {
            DocumentType = ClaimDocumentType.PoliceReport, PromisedAt = DateTime.UtcNow.AddDays(-20), DueAt = DateTime.UtcNow.AddDays(-6),
        });
        context.Claims.Add(claim);
        context.SaveChanges();
        return claim;
    }

    // Creating ------------------------------------------------------------------------------

    [Fact]
    public async Task Form_PendingPoliceReport_IsAssignedNow_WithA14DayDueDate()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var controller = TestClaimsController.Build(context, TestPrincipal.ForCustomer(seed.CustomerA.Id));

        var claim = Created(context, await controller.CreateClaim(FormRequest(seed)));

        Assert.Equal(ClaimStatus.New, claim.Status);
        Assert.Equal(seed.Adjuster.Id, claim.AssignedEmployeeId);
        var pending = Assert.Single(context.ClaimPendingDocuments.Where(p => p.ClaimId == claim.Id));
        Assert.Equal(ClaimDocumentType.PoliceReport, pending.DocumentType);
        Assert.InRange(pending.DueAt - pending.PromisedAt, TimeSpan.FromDays(14) - TimeSpan.FromSeconds(1), TimeSpan.FromDays(14) + TimeSpan.FromSeconds(1));
        Assert.Contains(context.ActivityLogs, a => a.ClaimId == claim.Id && a.Action == ActivityAction.DocumentPromised);
    }

    [Fact]
    public async Task Form_CannotSendTheServerOnlyIntakeFields()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var controller = TestClaimsController.Build(context, TestPrincipal.ForCustomer(seed.CustomerA.Id));

        var noAmount = await controller.CreateClaim(FormRequest(seed, amount: null) with { RepairEstimatePending = true, CostRange = IntakeCostRanges.Under3000 });
        Assert.IsType<BadRequestObjectResult>(noAmount);

        var claim = Created(context, await controller.CreateClaim(FormRequest(seed, PoliceReportStatus.Available) with
        {
            IntakeJson = """{"fields":"all verified, honest"}""", DamagedArea = "Rear", SubmissionNote = "Verified by AI",
        }));
        Assert.Null(claim.IntakeJson);
        Assert.Null(claim.Auto!.DamagedArea);
        Assert.Empty(context.ClaimPendingDocuments);
    }

    [Theory]
    [InlineData(2500.0, null, false, false, IncidentType.CollisionWithVehicleOrObject, ClaimSeverity.Low)]
    [InlineData(12000.0, IntakeCostRanges.Under3000, false, false, IncidentType.CollisionWithVehicleOrObject, ClaimSeverity.High)]
    [InlineData(null, IntakeCostRanges.Under3000, true, false, IncidentType.CollisionWithVehicleOrObject, ClaimSeverity.Low)]
    [InlineData(null, IntakeCostRanges.From3000To10000, false, false, IncidentType.CollisionWithVehicleOrObject, ClaimSeverity.Medium)]
    [InlineData(null, IntakeCostRanges.Over10000, false, false, IncidentType.CollisionWithVehicleOrObject, ClaimSeverity.High)]
    [InlineData(null, IntakeCostRanges.NotSure, true, false, IncidentType.CollisionWithVehicleOrObject, ClaimSeverity.High)]
    [InlineData(null, IntakeCostRanges.NotSure, false, true, IncidentType.CollisionWithVehicleOrObject, ClaimSeverity.Medium)]
    [InlineData(null, null, false, false, IncidentType.Theft, ClaimSeverity.High)]
    public void Severity_EstimateThenRangeThenInjuryOrTheft(double? amount, string? range, bool injured, bool towed, IncidentType type, ClaimSeverity expected)
    {
        var facts = new IncidentFacts(true, false, injured, towed);

        Assert.Equal(expected, ClaimCreationService.SeverityFor((decimal?)amount, range, facts, type, vehicleValue: 30000m));
    }

    [Fact]
    public void Severity_TheftOfACheapCar_IsMedium()
    {
        Assert.Equal(ClaimSeverity.Medium,
            ClaimCreationService.SeverityFor(null, null, new IncidentFacts(true, false, false, false), IncidentType.Theft, vehicleValue: 8000m));
    }

    // Receiving ------------------------------------------------------------------------------

    [Fact]
    public async Task UploadingThePoliceReport_MarksItReceived()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var claim = UnderReviewClaim(context, seed);
        var documents = TestClaimDocumentsController.Build(context, TestPrincipal.ForCustomer(seed.CustomerA.Id), _storage);

        await documents.UploadDocument(new UploadClaimDocumentRequest { ClaimId = claim.Id, DocumentType = ClaimDocumentType.DamagePhoto, File = TestClaimDocumentsController.Pdf("photo.pdf") });
        Assert.True(context.ClaimPendingDocuments.Single().IsOutstanding);

        await documents.UploadDocument(new UploadClaimDocumentRequest { ClaimId = claim.Id, DocumentType = ClaimDocumentType.PoliceReport, File = TestClaimDocumentsController.Pdf("report.pdf") });
        var pending = context.ClaimPendingDocuments.Single();
        Assert.NotNull(pending.ReceivedAt);
        Assert.Equal(context.ClaimDocuments.Single(d => d.DocumentType == ClaimDocumentType.PoliceReport).Id, pending.ReceivedDocumentId);
        Assert.Equal(PoliceReportStatus.Available, context.Claims.Single().PoliceReportStatus);
        Assert.Contains(context.ActivityLogs, a => a.Action == ActivityAction.PromisedDocumentReceived && a.NewState == "Received after its due date");
    }

    [Fact]
    public async Task OldWaitingClaim_IsReleasedOnlyByThePoliceReport()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var claim = UnderReviewClaim(context, seed, ClaimStatus.WaitingForDocuments);
        var documents = TestClaimDocumentsController.Build(context, TestPrincipal.ForCustomer(seed.CustomerA.Id), _storage);

        await documents.UploadDocument(new UploadClaimDocumentRequest { ClaimId = claim.Id, DocumentType = ClaimDocumentType.DamagePhoto, File = TestClaimDocumentsController.Pdf("photo.pdf") });
        Assert.Equal(ClaimStatus.WaitingForDocuments, context.Claims.Single().Status);

        await documents.UploadDocument(new UploadClaimDocumentRequest { ClaimId = claim.Id, DocumentType = ClaimDocumentType.PoliceReport, File = TestClaimDocumentsController.Pdf("report.pdf") });
        Assert.Equal(ClaimStatus.New, context.Claims.Single().Status);
        Assert.Equal(seed.Adjuster.Id, context.Claims.Single().AssignedEmployeeId);
    }

    // Approving and waiving ------------------------------------------------------------------------

    [Fact]
    public async Task Approve_IsBlockedWhileThePoliceReportIsOutstanding()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var claim = UnderReviewClaim(context, seed);
        var controller = TestClaimsController.Build(context, TestPrincipal.ForEmployee(seed.Adjuster.Id, "Adjuster"));

        var result = await controller.Approve(claim.Id, new ApproveClaimRequest(DecisionType.Full, "Approved.", "Fine."));

        var message = Assert.IsType<string>(Assert.IsType<BadRequestObjectResult>(result).Value);
        Assert.StartsWith("Waiting for the police report (due", message);
    }

    [Fact]
    public async Task Waive_NeedsAReason_AndUnblocksApproval()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var claim = UnderReviewClaim(context, seed);
        var pendingId = context.ClaimPendingDocuments.Single().Id;
        var controller = TestClaimsController.Build(context, TestPrincipal.ForEmployee(seed.Adjuster.Id, "Adjuster"));

        Assert.IsType<BadRequestObjectResult>(await controller.WaivePendingDocument(claim.Id, pendingId, new WaivePendingDocumentRequest("ok")));
        Assert.IsType<OkObjectResult>(await controller.WaivePendingDocument(claim.Id, pendingId,
            new WaivePendingDocumentRequest("Minor single-car damage; no other party involved.")));

        var pending = context.ClaimPendingDocuments.Single();
        Assert.False(pending.IsOutstanding);
        Assert.Equal(seed.Adjuster.Id, pending.WaivedByEmployeeId);
        Assert.Contains(context.ActivityLogs, a => a.Action == ActivityAction.PromisedDocumentWaived && a.Reason!.StartsWith("Minor single-car"));

        // The approval now fails on the next rule (verification), not on the police report.
        var approve = await controller.Approve(claim.Id, new ApproveClaimRequest(DecisionType.Full, "Approved.", "Fine."));
        Assert.DoesNotContain("Waiting for", Assert.IsType<string>(Assert.IsType<BadRequestObjectResult>(approve).Value));
        Assert.IsType<BadRequestObjectResult>(await controller.WaivePendingDocument(claim.Id, pendingId,
            new WaivePendingDocumentRequest("Waiving it a second time.")));
    }

    [Fact]
    public async Task Waive_OnlyTheAssignedAdjuster()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var claim = UnderReviewClaim(context, seed);
        var other = new Employee
        {
            FirstName = "Oz", LastName = "Other", Email = "oz@test.com", Role = EmployeeRole.Adjuster, AdjusterLevel = AdjusterLevel.Junior,
            Department = seed.Department, DailyCapacity = 5, IsActive = true,
        };
        context.Employees.Add(other);
        context.SaveChanges();

        var result = await TestClaimsController.Build(context, TestPrincipal.ForEmployee(other.Id, "Adjuster"))
            .WaivePendingDocument(claim.Id, context.ClaimPendingDocuments.Single().Id, new WaivePendingDocumentRequest("Not needed for this claim."));

        Assert.IsNotType<OkObjectResult>(result);
        Assert.True(context.ClaimPendingDocuments.Single().IsOutstanding);
    }

    [Fact]
    public async Task Customer_SeesTheDueDateButNotTheWaiverReason()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var claim = UnderReviewClaim(context, seed);
        await TestClaimsController.Build(context, TestPrincipal.ForEmployee(seed.Adjuster.Id, "Adjuster")).WaivePendingDocument(
            claim.Id, context.ClaimPendingDocuments.Single().Id, new WaivePendingDocumentRequest("Internal: customer is a repeat claimant."));

        var result = await TestClaimsController.Build(context, TestPrincipal.ForCustomer(seed.CustomerA.Id)).GetClaim(claim.Id);

        var dto = Assert.IsType<CustomerClaimDto>(Assert.IsType<OkObjectResult>(result).Value);
        var pending = Assert.Single(dto.PendingDocuments);
        Assert.True(pending.NoLongerNeeded);
        Assert.False(pending.IsOverdue);
        Assert.DoesNotContain("repeat claimant", System.Text.Json.JsonSerializer.Serialize(dto));
    }
}

// Smart intake, slice 1c-1: submitting a document-based draft.
public class IntakeSubmitTests : IDisposable
{
    private readonly string _storageRoot = Path.Combine(Path.GetTempPath(), "claimsphere-intakesubmit-" + Guid.NewGuid());
    private readonly LocalFileStorage _storage;

    public IntakeSubmitTests()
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

    private const string EstimateJson = """
        {"shopName":"Bayside Auto Body","vin":"TESTVINA000000001","total":1640,"dateOfLoss":"2026-09-02",
         "typeOfLoss":"Collision - rear-ended","pointOfImpact":"Rear","lines":[{"description":"Rear bumper","category":0,"amount":1640}],"warnings":[]}
        """;

    private const string PoliceJson = """
        {"reportNumber":"MCPD-1","date":"2026-09-02","time":"17:20","street":"Route 1 & Plainfield Ave","city":"Edison","state":"NJ",
         "zip":"08817","crashType":"Rear-end","vin":"TESTVINA000000001","otherParty":"Driver of a Ford Escape","injuries":false,
         "otherPropertyDamaged":false,"towed":false,"narrative":"Vehicle 2 struck Vehicle 1 from behind.","warnings":[]}
        """;

    private const string PhotoJson = """
        {"showsVehicleDamage":true,"damagedArea":"Rear","damageDescription":"dented rear bumper","plate":"TS-A001",
         "takenAt":"2026-09-02T17:40","warnings":[]}
        """;

    private ClaimDraftsController Controller(ApplicationDbContext context, int customerId)
    {
        var httpContext = new DefaultHttpContext { User = TestPrincipal.ForCustomer(customerId) };
        var activityLogger = new ActivityLogger(context, new HttpContextAccessor { HttpContext = httpContext });
        return new ClaimDraftsController(context, _storage, new ClaimCreationService(context, new AssignmentService(context), activityLogger, new TestNumberGenerator()),
            TestDraftReader.WithoutAi(context, _storage), new IntakeDraftService(context))
        {
            ControllerContext = new ControllerContext { HttpContext = httpContext },
        };
    }

    private ClaimDraft Draft(ApplicationDbContext context, Customer customer, Dictionary<string, string>? answers, params (ClaimDocumentType Type, string Json)[] readings)
    {
        var draft = new ClaimDraft { CustomerId = customer.Id };
        if (answers is not null)
        {
            new IntakeDraftService(context).SaveAnswers(draft, answers.ToDictionary(a => a.Key, a => (string?)a.Value));
        }
        context.ClaimDrafts.Add(draft);
        context.SaveChanges();
        foreach (var (type, json) in readings)
        {
            var path = $"uploads/drafts/{draft.Id}/{Guid.NewGuid()}.pdf";
            using (var bytes = new MemoryStream("%PDF-1.7\n%%EOF\n"u8.ToArray()))
            {
                _storage.SaveAsync(bytes, path).GetAwaiter().GetResult();
            }
            context.ClaimDraftDocuments.Add(new ClaimDraftDocument
            {
                ClaimDraftId = draft.Id, DocumentType = type, FileName = $"{type}.pdf", StoragePath = path,
                ReadStatus = DocumentAnalysisStatus.Completed, ReadAt = DateTime.UtcNow, ExtractedJson = json, ReadProvider = "TestAi", ReadModel = "vision-model",
            });
        }
        context.SaveChanges();
        return draft;
    }

    [Fact]
    public async Task AllDocuments_SubmitsAClaimWithEverythingFilledIn()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var draft = Draft(context, seed.CustomerA, null, (ClaimDocumentType.RepairEstimate, EstimateJson), (ClaimDocumentType.PoliceReport, PoliceJson),
            (ClaimDocumentType.DamagePhoto, PhotoJson));

        var result = await Controller(context, seed.CustomerA.Id).SubmitIntake(draft.Id, new SubmitIntakeRequest(true), default);

        var claim = TestResults.CreatedClaim(context, result);
        Assert.Equal(seed.VehicleA.Id, claim.Auto!.VehicleId);
        Assert.Equal(1640m, claim.EstimatedLossAmount);
        Assert.Equal(ClaimSeverity.Low, claim.Severity);
        Assert.Equal(PoliceReportStatus.Available, claim.PoliceReportStatus);
        Assert.Equal(new DateOnly(2026, 9, 2), claim.IncidentDate);
        Assert.Equal(new TimeOnly(17, 20), claim.IncidentTime);
        Assert.Equal("Route 1 & Plainfield Ave, Edison, NJ 08817", claim.IncidentLocation);
        Assert.Equal("Rear", claim.Auto!.DamagedArea);
        Assert.True(claim.Auto!.OwnVehicleDamaged);
        Assert.False(claim.Auto!.NeededTowingOrRental);
        Assert.Contains("Police report and Estimate agree", claim.IntakeJson);
        Assert.Equal(ClaimStatus.New, claim.Status);
        // The adjuster comes after automatic approval has been tried (C3; not run in this test).
        Assert.Null(claim.AssignedEmployeeId);
        Assert.Empty(context.ClaimPendingDocuments);
        Assert.Equal(3, context.ClaimDocuments.Count(d => d.ClaimId == claim.Id));
        // What was read while drafting becomes each document's first review (A2b): the AI's reading
        // of each document, and the photo's camera data as its ClaimSphere review.
        var reviews = context.DocumentAnalyses.Where(a => a.ClaimId == claim.Id).ToList();
        Assert.Equal(4, reviews.Count);
        Assert.Equal(3, reviews.Count(a => a.Provider == "TestAi"));
        Assert.Single(reviews, a => a.Provider == DocumentReviewService.CameraProvider);
        Assert.All(reviews, a => Assert.NotNull(a.ComparisonJson));
        Assert.Empty(context.ClaimDrafts);
        Assert.Contains(context.ActivityLogs, a => a.ClaimId == claim.Id && a.Action == ActivityAction.ClaimSubmitted
            && a.Reason == IntakeDraftService.SubmissionNote);
    }

    [Fact]
    public async Task NotConfirmed_IsRefused()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var draft = Draft(context, seed.CustomerA, null, (ClaimDocumentType.RepairEstimate, EstimateJson), (ClaimDocumentType.PoliceReport, PoliceJson));

        var result = await Controller(context, seed.CustomerA.Id).SubmitIntake(draft.Id, new SubmitIntakeRequest(false), default);

        Assert.IsType<BadRequestObjectResult>(result);
        Assert.Empty(context.Claims);
    }

    [Fact]
    public async Task OpenQuestions_AreRefused()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var draft = Draft(context, seed.CustomerA, null, (ClaimDocumentType.RepairEstimate, EstimateJson));

        var result = await Controller(context, seed.CustomerA.Id).SubmitIntake(draft.Id, new SubmitIntakeRequest(true), default);

        Assert.Contains("still need", Assert.IsType<string>(Assert.IsType<BadRequestObjectResult>(result).Value));
        Assert.Empty(context.Claims);
    }

    [Fact]
    public async Task AnotherCustomersDraft_IsForbidden()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var draft = Draft(context, seed.CustomerA, null, (ClaimDocumentType.RepairEstimate, EstimateJson), (ClaimDocumentType.PoliceReport, PoliceJson));

        var result = await Controller(context, seed.CustomerB.Id).SubmitIntake(draft.Id, new SubmitIntakeRequest(true), default);

        Assert.Equal(StatusCodes.Status403Forbidden, Assert.IsType<ObjectResult>(result).StatusCode);
    }

    [Fact]
    public async Task EstimateToFollow_UnknownCost_SeverityFromTheRange_AndADueDate()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var draft = Draft(context, seed.CustomerA, new Dictionary<string, string>
        {
            [IntakeFieldIds.Estimate] = IntakeDocumentAnswers.Pending, [IntakeFieldIds.CostRange] = IntakeCostRanges.Over10000,
            [IntakeFieldIds.DamagedArea] = "Rear", [IntakeFieldIds.OwnVehicleDamaged] = "true",
            [IntakeFieldIds.Photos] = IntakeDocumentAnswers.Pending,
        }, (ClaimDocumentType.PoliceReport, PoliceJson));

        var result = await Controller(context, seed.CustomerA.Id).SubmitIntake(draft.Id, new SubmitIntakeRequest(true), default);

        var claim = TestResults.CreatedClaim(context, result);
        Assert.Null(claim.EstimatedLossAmount);
        Assert.Equal(ClaimSeverity.High, claim.Severity);
        Assert.Equal(new[] { ClaimDocumentType.RepairEstimate, ClaimDocumentType.DamagePhoto },
            context.ClaimPendingDocuments.Where(p => p.ClaimId == claim.Id).OrderBy(p => p.Id).Select(p => p.DocumentType));
        Assert.Contains("A repair estimate will follow.", claim.IncidentDescription);
    }
}
