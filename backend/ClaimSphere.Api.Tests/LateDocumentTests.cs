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

// A2: a document reaching a claim after it was submitted is read (layout rules first), counted
// toward a promise only if it really is that kind of document, compared with the claim, and a
// repair estimate fills in an unknown cost and decides severity (moving a still-New claim that
// becomes High to a senior adjuster). Real sample PDFs, so the layout rules run for real.
public class LateDocumentTests : IDisposable
{
    private readonly string _storageRoot = Path.Combine(Path.GetTempPath(), "claimsphere-late-" + Guid.NewGuid());
    private readonly LocalFileStorage _storage;

    public LateDocumentTests()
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

    private static IFormFile File(string relative, string? asName = null)
    {
        var bytes = System.IO.File.ReadAllBytes(DraftDocumentReadingTests.Sample(Path.GetFileName(relative), Path.GetDirectoryName(relative)!));
        return new FormFile(new MemoryStream(bytes), 0, bytes.Length, "File", asName ?? Path.GetFileName(relative));
    }

    private const string MarcusReport = "intake/3-marcus-sideswipe-report-later/later/model-y-police-report.pdf";
    private const string JordanEstimate = "intake/1-jordan-rear-end-complete/camry-repair-estimate.pdf";
    private const string CivicEstimate = "CL13/attached/civic-repair-estimate.pdf"; // $24,200 → High

    // Matches Marcus's police report except for the test car's VIN.
    private static Claim AddClaim(ApplicationDbContext context, TestSeed seed, Action<Claim>? change = null,
        ClaimDocumentType? promised = ClaimDocumentType.PoliceReport, Employee? adjuster = null)
    {
        var claim = new Claim
        {
            Auto = new AutoClaimDetails { Vehicle = seed.VehicleA, OwnVehicleDamaged = true, OtherPropertyDamaged = true, DamagedArea = "Rear" },
            ClaimNumber = "CLM-LATE", Policy = seed.PolicyA, Customer = seed.CustomerA, Department = seed.Department,
            AssignedEmployee = adjuster ?? seed.Adjuster, IncidentType = IncidentType.CollisionWithVehicleOrObject, IncidentTypeLabel = "Collision",
            IncidentDescription = "Sideswiped", IncidentDate = new DateOnly(2026, 10, 1), IncidentTime = new TimeOnly(8, 15),
            IncidentLocation = "US-9 Southbound near Exit 135, Woodbridge, NJ 07095", EstimatedLossAmount = 3220m,
            PoliceReportStatus = PoliceReportStatus.Pending, Status = ClaimStatus.UnderReview, Severity = ClaimSeverity.Medium,
        };
        change?.Invoke(claim);
        if (promised is { } type)
        {
            claim.PendingDocuments.Add(new ClaimPendingDocument { DocumentType = type, PromisedAt = DateTime.UtcNow.AddDays(-2), DueAt = DateTime.UtcNow.AddDays(12) });
        }
        context.Claims.Add(claim);
        context.SaveChanges();
        return claim;
    }

    private Microsoft.AspNetCore.Mvc.IActionResult Upload(ApplicationDbContext context, TestSeed seed, Claim claim, ClaimDocumentType type,
        IFormFile file, DraftDocumentReader? reader = null) =>
        TestClaimDocumentsController.Build(context, TestPrincipal.ForCustomer(seed.CustomerA.Id), _storage, reader)
            .UploadDocument(new UploadClaimDocumentRequest { ClaimId = claim.Id, DocumentType = type, File = file })
            .GetAwaiter().GetResult();

    private DraftDocumentReader ReaderWithAi(ApplicationDbContext context, FakeAiTextService ai)
    {
        var options = Options.Create(new AiOptions
        {
            DefaultProvider = "TestAi",
            Providers = { ["TestAi"] = new AiProviderOptions { BaseUrl = "http://test-ai", RequiresToken = false, Models = { [AiTasks.DocumentReading] = "vision-model" } } },
        });
        return new DraftDocumentReader(context, _storage, new AiProviderRegistry(options), ai, options, NullLogger<DraftDocumentReader>.Instance);
    }

    private static List<ComparisonRow> Rows(ApplicationDbContext context, int documentId) =>
        ClaimDocumentService.ToDto(context.ClaimDocuments.Single(d => d.Id == documentId)).Comparison!;

    private static ComparisonResult Result(List<ComparisonRow> rows, string field) => rows.Single(r => r.Field == field).Result;

    [Fact]
    public void PromisedPoliceReport_IsCheckedReceivedAndCompared()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var claim = AddClaim(context, seed);

        var created = Assert.IsType<CreatedResult>(Upload(context, seed, claim, ClaimDocumentType.PoliceReport, File(MarcusReport)));

        Assert.Equal(DocumentReadCheck.Confirmed, Assert.IsType<CustomerClaimDocumentDto>(created.Value).ReadCheck);
        var document = context.ClaimDocuments.Single();
        Assert.Equal(LayoutReading.Provider, document.ReadProvider);
        Assert.Equal("layout rules", ClaimDocumentService.ToDto(document).ReadBy);
        Assert.NotNull(context.ClaimPendingDocuments.Single().ReceivedAt);
        Assert.Equal(PoliceReportStatus.Available, context.Claims.Single().PoliceReportStatus);

        var rows = Rows(context, document.Id);
        Assert.Equal(ComparisonResult.Match, Result(rows, "Date"));
        Assert.Equal(ComparisonResult.Match, Result(rows, "Time"));
        Assert.Equal(ComparisonResult.Match, Result(rows, "Location"));
        Assert.Equal(ComparisonResult.Mismatch, Result(rows, "Vehicle (VIN)")); // the test car isn't Marcus's Model Y
        Assert.Equal(ComparisonResult.Match, Result(rows, "Another vehicle or property damaged"));
        Assert.Equal(ComparisonResult.Match, Result(rows, "Someone else injured"));
        Assert.Equal(ComparisonResult.Match, Result(rows, "Towed"));
        Assert.Contains(context.ActivityLogs, a => a.Action == ActivityAction.DocumentRead && a.NewState == "Police report read · 1 difference with the claim");
    }

    [Fact]
    public void Differences_MarkTheCustomersOwnAnswers_AndChangeNothing()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var claim = AddClaim(context, seed, c =>
        {
            c.IncidentTime = new TimeOnly(9, 30);
            c.IncidentLocation = "Route 1, Edison, NJ 08817";
            c.Auto!.OtherPropertyDamaged = false;
            c.IntakeJson = """{"fields":[{"id":"incidentTime","status":1},{"id":"street","status":1},{"id":"otherPropertyDamaged","status":1}],"coverage":[]}""";
        });

        Upload(context, seed, claim, ClaimDocumentType.PoliceReport, File(MarcusReport));

        var rows = Rows(context, context.ClaimDocuments.Single().Id);
        var time = rows.Single(r => r.Field == "Time");
        Assert.Equal((ComparisonResult.Mismatch, "9:30 am · customer's answer", "8:15 am"), (time.Result, time.ClaimSphereValue, time.EstimateValue));
        Assert.Equal(ComparisonResult.Mismatch, Result(rows, "Location"));
        // The report names another driver, which is context: it doesn't say the customer damaged them.
        Assert.Equal(ComparisonResult.Context, Result(rows, "Another vehicle or property damaged"));
        var stored = context.Claims.Single();
        Assert.Equal(new TimeOnly(9, 30), stored.IncidentTime); // nothing on the claim changed
        Assert.False(stored.Auto!.OtherPropertyDamaged);
    }

    [Fact]
    public void AFileThatIsntAPoliceReport_IsKeptAsOther_AndThePromiseStaysOpen()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var claim = AddClaim(context, seed);
        var ai = new FakeAiTextService { Response = """{"note":"This is an insurance card"}""" };

        var created = Assert.IsType<CreatedResult>(Upload(context, seed, claim, ClaimDocumentType.PoliceReport,
            File("intake/1-jordan-rear-end-complete/camry-rear.jpg", "scan-insurance-card.jpg"), ReaderWithAi(context, ai)));

        var dto = Assert.IsType<CustomerClaimDocumentDto>(created.Value);
        Assert.Equal((DocumentReadCheck.NotThisKind, ClaimDocumentType.Other), (dto.ReadCheck!.Value, dto.DocumentType));
        var promise = context.ClaimPendingDocuments.Single();
        Assert.True(promise.IsOutstanding);
        Assert.Equal(dto.Id, promise.RejectedDocumentId);
        Assert.Equal(PoliceReportStatus.Pending, context.Claims.Single().PoliceReportStatus);
        Assert.Contains(context.ActivityLogs, a => a.Action == ActivityAction.DocumentRead && a.NewState!.Contains("doesn't look like a police report"));
    }

    [Fact]
    public void WhenItCantBeChecked_ItCountsAsReceived_NotChecked()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var claim = AddClaim(context, seed);
        var ai = new FakeAiTextService { Throw = new AiUnavailableException("down") };

        Upload(context, seed, claim, ClaimDocumentType.PoliceReport, TestClaimDocumentsController.Pdf("report.pdf"), ReaderWithAi(context, ai));

        Assert.Equal(DocumentReadCheck.NotChecked, context.ClaimDocuments.Single().ReadCheck);
        Assert.NotNull(context.ClaimPendingDocuments.Single().ReceivedAt);
        Assert.Contains(context.ActivityLogs, a => a.NewState == "Police report received (not checked automatically)");
    }

    [Fact]
    public void ALateEstimate_FillsInAnUnknownCost_AndDecidesSeverity()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var claim = AddClaim(context, seed, c => c.EstimatedLossAmount = null, ClaimDocumentType.RepairEstimate);

        Upload(context, seed, claim, ClaimDocumentType.RepairEstimate, File(JordanEstimate));

        var stored = context.Claims.Single();
        Assert.Equal(1640m, stored.EstimatedLossAmount);
        Assert.True(stored.LossFromEstimate);
        Assert.Equal(ClaimSeverity.Low, stored.Severity);
        Assert.NotNull(context.ClaimPendingDocuments.Single().ReceivedAt);
        Assert.Contains(context.ActivityLogs, a => a.Action == ActivityAction.SeverityChanged && a.PreviousState == "Medium" && a.NewState == "Low");
        var cost = Rows(context, context.ClaimDocuments.Single().Id).Single(r => r.Field == "Cost");
        Assert.Equal(("Not known yet", "$1,640.00", ComparisonResult.Context), (cost.ClaimSphereValue, cost.EstimateValue, cost.Result));
    }

    [Fact]
    public void ALateEstimate_ForAnUnknownCost_SetsTheFirstReserve_AndKeepsTheReportedCostEmpty()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var claim = AddClaim(context, seed, c => c.EstimatedLossAmount = null, ClaimDocumentType.RepairEstimate);

        Upload(context, seed, claim, ClaimDocumentType.RepairEstimate, File(JordanEstimate));

        var row = Assert.Single(context.ClaimTransactions);
        Assert.Equal((Models.TransactionType.ReserveSet, 1640m, "Repair estimate received"), (row.TransactionType, row.Amount, row.Reason));
        Assert.Null(context.Claims.Single().ReportedLossAmount);
    }

    [Fact]
    public void AnEstimateKeepsTheCustomersAmount_ButSeverityFollowsTheEstimate()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var claim = AddClaim(context, seed, promised: null);

        Upload(context, seed, claim, ClaimDocumentType.RepairEstimate, File(JordanEstimate));

        var stored = context.Claims.Single();
        Assert.Equal(3220m, stored.EstimatedLossAmount);
        Assert.False(stored.LossFromEstimate);
        Assert.Equal(ClaimSeverity.Low, stored.Severity);
    }

    private static Employee Junior(ApplicationDbContext context, TestSeed seed)
    {
        var junior = new Employee
        {
            FirstName = "Jo", LastName = "Junior", Email = "jo@test.com", Role = EmployeeRole.Adjuster, AdjusterLevel = AdjusterLevel.Junior,
            Department = seed.Department, DailyCapacity = 5, IsActive = true,
        };
        context.Employees.Add(junior);
        context.SaveChanges();
        return junior;
    }

    [Fact]
    public void BecomingHigh_WhileNew_MovesTheClaimToASeniorAdjuster()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var junior = Junior(context, seed);
        var claim = AddClaim(context, seed, c => { c.EstimatedLossAmount = null; c.Status = ClaimStatus.New; }, ClaimDocumentType.RepairEstimate, junior);

        Upload(context, seed, claim, ClaimDocumentType.RepairEstimate, File(CivicEstimate));

        var stored = context.Claims.Single();
        Assert.Equal(ClaimSeverity.High, stored.Severity);
        Assert.Equal(seed.Adjuster.Id, stored.AssignedEmployeeId); // the seed's senior adjuster
        Assert.Contains(context.ActivityLogs, a => a.Action == ActivityAction.ClaimAssigned && a.PreviousState == "Jo Junior"
            && a.Reason == "Severity raised to High; High claims go to a senior adjuster");
    }

    [Fact]
    public void BecomingHigh_UnderReview_KeepsTheAdjuster_WithANote()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var junior = Junior(context, seed);
        var claim = AddClaim(context, seed, c => c.EstimatedLossAmount = null, ClaimDocumentType.RepairEstimate, junior);

        Upload(context, seed, claim, ClaimDocumentType.RepairEstimate, File(CivicEstimate));

        Assert.Equal(junior.Id, context.Claims.Single().AssignedEmployeeId);
        Assert.Contains(context.ActivityLogs, a => a.Action == ActivityAction.SeverityChanged
            && a.Reason == "Estimate total $24,200. A senior adjuster is recommended for High claims");
    }

    [Fact]
    public void APhotoTakenBeforeTheIncident_IsADifference()
    {
        var claim = new Claim { Auto = new AutoClaimDetails { Vehicle = new Vehicle { LicensePlate = "NJ-AL2302" }, DamagedArea = "Rear" }, IncidentDate = new DateOnly(2026, 10, 5)};
        var photo = """{"showsVehicleDamage":true,"damagedArea":"Rear","plate":"NJ-XX9999","takenAt":"2026-09-28T10:00","warnings":[]}""";

        var rows = LateDocumentComparison.Compare(ClaimDocumentType.DamagePhoto, photo, claim);

        Assert.Equal(ComparisonResult.Match, Result(rows, "Damaged area"));
        Assert.Equal(ComparisonResult.Mismatch, Result(rows, "Photo taken"));
        Assert.Equal(ComparisonResult.Context, Result(rows, "Plate")); // may be misread: never a difference
    }
}
