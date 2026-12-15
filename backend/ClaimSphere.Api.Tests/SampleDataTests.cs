using ClaimSphere.Api.Data;
using ClaimSphere.Api.Models;
using ClaimSphere.Api.Services;
using ClaimSphere.Api.Tests.Helpers;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using Claim = ClaimSphere.Api.Models.Claim;

namespace ClaimSphere.Api.Tests;

// Seeded scenario claims and their sample documents (sample-documents/README.md), and the
// adjuster's correction of a document uploaded under the wrong type.
public class SampleDataTests : IDisposable
{
    private readonly string _storageRoot = Path.Combine(Path.GetTempPath(), "claimsphere-seed-" + Guid.NewGuid());

    public void Dispose()
    {
        if (Directory.Exists(_storageRoot))
        {
            Directory.Delete(_storageRoot, recursive: true);
        }
    }

    // The repo's sample-documents folder, found by walking up from the test binaries.
    private static string SampleDocumentsRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "sample-documents");
            if (Directory.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new DirectoryNotFoundException("sample-documents folder not found above the test output directory.");
    }

    [Fact]
    public async Task EverySeededDocument_HasItsSampleFile_CopiedIntoStorage()
    {
        using var context = TestDb.Create();
        await DbSeeder.SeedAsync(context, new TestNumberGenerator());
        var storage = new LocalFileStorage(_storageRoot);

        await DbSeeder.SeedDocumentFilesAsync(context, storage, SampleDocumentsRoot(), NullLogger.Instance);
        await DbSeeder.SeedDocumentFilesAsync(context, storage, SampleDocumentsRoot(), NullLogger.Instance); // re-run is harmless

        var documents = context.ClaimDocuments.ToList();
        Assert.Equal(24, documents.Count);   // 22 for car claims + 2 photos of the home claim
        foreach (var document in documents)
        {
            Assert.StartsWith(DbSeeder.SeedStoragePrefix, document.StoragePath);
            await using var stream = await storage.OpenReadAsync(document.StoragePath);
            Assert.NotNull(stream);
            Assert.Equal(DocumentReviewStatus.PendingReview, document.ReviewStatus);
            Assert.True(document.IsVisibleToCustomer);
        }
    }

    // Demo claims carry realistic submitted dates (the Dashboard charts rely on them): never
    // before the incident, never after one of their own documents was uploaded.
    [Fact]
    public async Task SeededClaims_AreSubmittedAfterTheIncident_AndBeforeTheirDocuments()
    {
        using var context = TestDb.Create();
        await DbSeeder.SeedAsync(context, new TestNumberGenerator());

        foreach (var claim in context.Claims.ToList())
        {
            Assert.True(claim.CreatedAt >= claim.IncidentDate.ToDateTime(TimeOnly.MinValue), claim.ClaimNumber);
            Assert.True(claim.CreatedAt < DateTime.UtcNow.AddDays(-1), claim.ClaimNumber);
            foreach (var document in context.ClaimDocuments.Where(d => d.ClaimId == claim.Id).ToList())
            {
                Assert.True(claim.CreatedAt < document.UploadedAt, $"{claim.ClaimNumber} {document.FileName}");
            }
        }
    }

    [Fact]
    public async Task ScenarioClaims_AreSeededForEveryAdjuster()
    {
        using var context = TestDb.Create();
        await DbSeeder.SeedAsync(context, new TestNumberGenerator());

        Assert.Equal(19, context.Claims.Count());   // 16 car claims, Jordan's kitchen fire (CL17), the stage 5 examples (CL18, CL19)
        var home = context.Claims.Include(c => c.PendingDocuments).Single(c => c.ClaimNumber == "CL17");
        Assert.Equal((IncidentType.Fire, ClaimSeverity.High, "sam@test.com"),
            (home.IncidentType, home.Severity, context.Employees.Single(e => e.Id == home.AssignedEmployeeId).Email));
        Assert.True(home.Property!.HouseDamaged && home.Property.BelongingsDamaged && home.Property.StayedElsewhere);
        Assert.Equal(ClaimDocumentType.FireReport, Assert.Single(home.PendingDocuments).DocumentType);
        var dana = context.Employees.Single(e => e.Email == "dana@test.com").Id;
        Assert.Contains(context.Claims, c => c.AssignedEmployeeId == dana && c.Status == ClaimStatus.UnderReview);
        Assert.Contains(context.Claims, c => c.AssignedEmployeeId == dana && c.Status == ClaimStatus.New);

        // CL15: reported from documents with the police report promised; approval waits for it.
        var promised = context.Claims.Include(c => c.PendingDocuments).Single(c => c.ClaimNumber == "CL15");
        var report = Assert.Single(promised.PendingDocuments);
        Assert.Equal(ClaimDocumentType.PoliceReport, report.DocumentType);
        Assert.Equal(DateTime.UtcNow.Date.AddDays(DbSeeder.PoliceReportDueInDays).AddHours(8), report.DueAt);   // still to come
        Assert.Equal(DateTime.UtcNow.Date.AddDays(DbSeeder.EstimateDueInDays).AddHours(8),
            Assert.Single(context.Claims.Include(c => c.PendingDocuments).Single(c => c.ClaimNumber == "CL16").PendingDocuments).DueAt);
        Assert.True(report.IsOutstanding);
        Assert.Equal(PoliceReportStatus.Pending, promised.PoliceReportStatus);

        // CL14: weather damage without Comprehensive reaches the adjuster with nothing payable.
        var denial = context.Claims.Single(c => c.ClaimNumber == "CL14");
        Assert.Empty(context.ClaimCoverages.Where(cc => cc.ClaimId == denial.Id));
        Assert.Single(context.ClaimDocuments, d => d.ClaimId == denial.Id);
    }

    [Fact]
    public async Task Adjuster_CorrectsADocumentType_AndItIsAudited()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var claim = SeedClaim(context, seed, ClaimStatus.UnderReview);
        var document = AddDocument(context, claim, ClaimDocumentType.Other);
        var controller = TestClaimDocumentsController.Build(context,
            TestPrincipal.ForEmployee(seed.Adjuster.Id, "Adjuster"), new LocalFileStorage(_storageRoot));

        var ok = Assert.IsType<OkObjectResult>(await controller.SetDocumentType(document.Id,
            new Controllers.SetDocumentTypeRequest(ClaimDocumentType.RepairEstimate)));

        Assert.Equal(ClaimDocumentType.RepairEstimate, Assert.IsType<ClaimDocumentDto>(ok.Value).DocumentType);
        Assert.Equal(ClaimDocumentType.RepairEstimate, (await context.ClaimDocuments.FindAsync(document.Id))!.DocumentType);
        var audit = Assert.Single(context.ActivityLogs, a => a.Action == ActivityAction.DocumentTypeChanged);
        Assert.Equal("Other", audit.PreviousState);
        Assert.Equal("RepairEstimate", audit.NewState);
    }

    [Fact]
    public async Task DocumentType_CannotBeChanged_ByOthers_OrOnADecidedClaim()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var open = AddDocument(context, SeedClaim(context, seed, ClaimStatus.UnderReview), ClaimDocumentType.Other);
        var decided = AddDocument(context, SeedClaim(context, seed, ClaimStatus.Approved), ClaimDocumentType.Other);
        var request = new Controllers.SetDocumentTypeRequest(ClaimDocumentType.RepairEstimate);
        var storage = new LocalFileStorage(_storageRoot);

        var other = TestClaimDocumentsController.Build(context, TestPrincipal.ForEmployee(999, "Adjuster"), storage);
        Assert.Equal(StatusCodes.Status403Forbidden,
            Assert.IsType<ObjectResult>(await other.SetDocumentType(open.Id, request)).StatusCode);

        var assigned = TestClaimDocumentsController.Build(context, TestPrincipal.ForEmployee(seed.Adjuster.Id, "Adjuster"), storage);
        Assert.IsType<BadRequestObjectResult>(await assigned.SetDocumentType(decided.Id, request));
        Assert.IsType<NotFoundResult>(await assigned.SetDocumentType(9999, request));
        Assert.All(context.ClaimDocuments, d => Assert.Equal(ClaimDocumentType.Other, d.DocumentType));
        Assert.Empty(context.ActivityLogs);
    }

    private static Claim SeedClaim(ApplicationDbContext context, TestSeed seed, ClaimStatus status)
    {
        var claim = new Claim
        {
            Auto = new AutoClaimDetails { Vehicle = seed.VehicleA },
            ClaimNumber = "CLM-TEST-TYPE",
            Policy = seed.PolicyA,
            Customer = seed.CustomerA,
            Department = seed.Department,
            AssignedEmployee = seed.Adjuster,
            IncidentType = IncidentType.CollisionWithVehicleOrObject,
            IncidentTypeLabel = "Collision",
            IncidentDescription = "Test",
            IncidentDate = new DateOnly(2026, 9, 1),
            IncidentTime = new TimeOnly(9, 0),
            IncidentLocation = "123 Test St",
            EstimatedLossAmount = 1500m,
            PoliceReportStatus = PoliceReportStatus.Available,
            Status = status,
            Severity = ClaimSeverity.Low,
        };
        context.Claims.Add(claim);
        context.SaveChanges();
        return claim;
    }

    private static ClaimDocument AddDocument(ApplicationDbContext context, Claim claim, ClaimDocumentType type)
    {
        var document = new ClaimDocument
        {
            ClaimId = claim.Id, DocumentType = type, FileName = "estimate.pdf", StoragePath = "uploads/test/estimate.pdf", IsVisibleToCustomer = true,
        };
        context.ClaimDocuments.Add(document);
        context.SaveChanges();
        return document;
    }
}
