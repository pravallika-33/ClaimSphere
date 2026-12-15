using System.Security.Claims;
using ClaimSphere.Api.Controllers;
using ClaimSphere.Api.Models;
using ClaimSphere.Api.Services;
using ClaimSphere.Api.Tests.Helpers;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Xunit;
using Claim = ClaimSphere.Api.Models.Claim;

namespace ClaimSphere.Api.Tests;

// Adjuster uploads (internal by default, reviewed by the uploader), document review,
// customer visibility, and that customers never see hidden files or internal review state.
public class ClaimDocumentsTests : IDisposable
{
    private readonly string _storageRoot = Path.Combine(Path.GetTempPath(), "claimsphere-docs-" + Guid.NewGuid());
    private readonly LocalFileStorage _storage;

    public ClaimDocumentsTests()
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

    private ClaimDocumentsController Controller(Data.ApplicationDbContext context, ClaimsPrincipal user) =>
        TestClaimDocumentsController.Build(context, user, _storage);

    private static ClaimsPrincipal Adjuster(TestSeed seed) => TestPrincipal.ForEmployee(seed.Adjuster.Id, "Adjuster");
    private static ClaimsPrincipal OtherAdjuster() => TestPrincipal.ForEmployee(999, "Adjuster");
    private static ClaimsPrincipal Customer(TestSeed seed) => TestPrincipal.ForCustomer(seed.CustomerA.Id);

    private static Claim SeedClaim(Data.ApplicationDbContext context, TestSeed seed, ClaimStatus status = ClaimStatus.UnderReview)
    {
        var claim = new Claim
        {
            Auto = new AutoClaimDetails { Vehicle = seed.VehicleA },
            ClaimNumber = "CLM-TEST-DOC",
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

    private async Task<CustomerClaimDocumentDto> CustomerUpload(Data.ApplicationDbContext context, TestSeed seed, Claim claim)
    {
        var result = await Controller(context, Customer(seed)).UploadDocument(new UploadClaimDocumentRequest
        {
            ClaimId = claim.Id, DocumentType = ClaimDocumentType.DamagePhoto, File = TestClaimDocumentsController.Pdf("photos.pdf"),
        });
        return Assert.IsType<CustomerClaimDocumentDto>(Assert.IsType<CreatedResult>(result).Value);
    }

    private async Task<ClaimDocumentDto> AdjusterUpload(Data.ApplicationDbContext context, TestSeed seed, Claim claim, bool visible = false)
    {
        var result = await Controller(context, Adjuster(seed)).UploadAdjusterDocument(claim.Id, new UploadAdjusterDocumentRequest
        {
            DocumentType = ClaimDocumentType.RepairEstimate, VisibleToCustomer = visible, File = TestClaimDocumentsController.Pdf("appraisal.pdf"),
        });
        return Assert.IsType<ClaimDocumentDto>(Assert.IsType<CreatedResult>(result).Value);
    }

    private static void AssertStatus(int expected, IActionResult result) =>
        Assert.Equal(expected, Assert.IsAssignableFrom<ObjectResult>(result).StatusCode);

    [Fact]
    public async Task CustomerUpload_IsVisibleToCustomer_AndPendingReview()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var claim = SeedClaim(context, seed);

        var dto = await CustomerUpload(context, seed, claim);

        var saved = await context.ClaimDocuments.FindAsync(dto.Id);
        Assert.True(saved!.IsVisibleToCustomer);
        Assert.Equal(DocumentReviewStatus.PendingReview, saved.ReviewStatus);
        Assert.Null(saved.UploadedByEmployeeId);
        Assert.True(await _storage.ExistsAsync(saved.StoragePath));
    }

    [Fact]
    public async Task AdjusterUpload_IsInternalByDefault_ReviewedByUploader_AndLogged()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var claim = SeedClaim(context, seed);

        var dto = await AdjusterUpload(context, seed, claim);

        Assert.False(dto.IsVisibleToCustomer);
        Assert.Equal(DocumentReviewStatus.Reviewed, dto.ReviewStatus);
        Assert.Equal("Ada Adjuster", dto.UploadedByName);
        Assert.Equal("Ada Adjuster", dto.ReviewedByName);
        Assert.Null(dto.InformationRequestId);
        Assert.Single(context.ActivityLogs, a => a.ClaimId == claim.Id && a.Action == ActivityAction.DocumentUploaded);
    }

    [Fact]
    public async Task AdjusterUpload_CanBeSharedAtUpload()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var claim = SeedClaim(context, seed);

        Assert.True((await AdjusterUpload(context, seed, claim, visible: true)).IsVisibleToCustomer);
    }

    [Fact]
    public async Task AdjusterUpload_IsRejected_ForOthers_BadFiles_AndClosedClaims()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var claim = SeedClaim(context, seed);
        UploadAdjusterDocumentRequest Request(IFormFile file) => new() { DocumentType = ClaimDocumentType.Other, File = file };

        AssertStatus(403, await Controller(context, OtherAdjuster()).UploadAdjusterDocument(claim.Id, Request(TestClaimDocumentsController.Pdf())));
        AssertStatus(403, await Controller(context, Customer(seed)).UploadAdjusterDocument(claim.Id, Request(TestClaimDocumentsController.Pdf())));

        var fake = new byte[] { 0x4D, 0x5A, 0x90, 0x00, 1, 2, 3, 4 };
        var disguised = new FormFile(new MemoryStream(fake), 0, fake.Length, "File", "estimate.pdf");
        Assert.IsType<BadRequestObjectResult>(await Controller(context, Adjuster(seed)).UploadAdjusterDocument(claim.Id, Request(disguised)));

        var approved = SeedClaim(context, seed, ClaimStatus.Approved);
        Assert.IsType<BadRequestObjectResult>(await Controller(context, Adjuster(seed)).UploadAdjusterDocument(approved.Id, Request(TestClaimDocumentsController.Pdf())));

        Assert.IsType<NotFoundResult>(await Controller(context, Adjuster(seed)).UploadAdjusterDocument(9999, Request(TestClaimDocumentsController.Pdf())));
        Assert.Empty(context.ClaimDocuments);
    }

    [Fact]
    public async Task Review_MarksReviewedOrNeedsAttention_WithRules()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var claim = SeedClaim(context, seed);
        var doc = await CustomerUpload(context, seed, claim);
        var controller = Controller(context, Adjuster(seed));

        Assert.IsType<BadRequestObjectResult>(await controller.ReviewDocument(doc.Id, new ReviewDocumentRequest(DocumentReviewStatus.NeedsAttention, " ")));
        Assert.IsType<BadRequestObjectResult>(await controller.ReviewDocument(doc.Id, new ReviewDocumentRequest(DocumentReviewStatus.PendingReview, null)));

        var flagged = Assert.IsType<ClaimDocumentDto>(Assert.IsType<OkObjectResult>(
            await controller.ReviewDocument(doc.Id, new ReviewDocumentRequest(DocumentReviewStatus.NeedsAttention, "Photo is blurry."))).Value);
        Assert.Equal(DocumentReviewStatus.NeedsAttention, flagged.ReviewStatus);
        Assert.Equal("Photo is blurry.", flagged.ReviewNote);
        Assert.Equal("Ada Adjuster", flagged.ReviewedByName);

        var reviewed = Assert.IsType<ClaimDocumentDto>(Assert.IsType<OkObjectResult>(
            await controller.ReviewDocument(doc.Id, new ReviewDocumentRequest(DocumentReviewStatus.Reviewed, null))).Value);
        Assert.Equal(DocumentReviewStatus.Reviewed, reviewed.ReviewStatus);
        Assert.Null(reviewed.ReviewNote);

        var reviewEvents = context.ActivityLogs.Where(a => a.Action == ActivityAction.DocumentReviewed).OrderBy(a => a.Id).ToList();
        Assert.Collection(reviewEvents,
            e => { Assert.Equal("PendingReview", e.PreviousState); Assert.Equal("NeedsAttention", e.NewState); },
            e => { Assert.Equal("NeedsAttention", e.PreviousState); Assert.Equal("Reviewed", e.NewState); });
    }

    [Fact]
    public async Task Review_IsRejected_ForOthers_AndWhenNotUnderReview()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var claim = SeedClaim(context, seed, ClaimStatus.MoreInfoRequired);
        var doc = await CustomerUpload(context, seed, claim);
        var request = new ReviewDocumentRequest(DocumentReviewStatus.Reviewed, null);

        AssertStatus(403, await Controller(context, OtherAdjuster()).ReviewDocument(doc.Id, request));
        Assert.IsType<BadRequestObjectResult>(await Controller(context, Adjuster(seed)).ReviewDocument(doc.Id, request));
        Assert.IsType<NotFoundResult>(await Controller(context, Adjuster(seed)).ReviewDocument(9999, request));
        Assert.Equal(DocumentReviewStatus.PendingReview, (await context.ClaimDocuments.FindAsync(doc.Id))!.ReviewStatus);
    }

    [Fact]
    public async Task Visibility_CanBeToggled_OnAdjusterUploadsOnly()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var claim = SeedClaim(context, seed);
        var adjusterDoc = await AdjusterUpload(context, seed, claim);
        var customerDoc = await CustomerUpload(context, seed, claim);
        var controller = Controller(context, Adjuster(seed));

        var shared = Assert.IsType<ClaimDocumentDto>(Assert.IsType<OkObjectResult>(
            await controller.SetVisibility(adjusterDoc.Id, new SetDocumentVisibilityRequest(true))).Value);
        Assert.True(shared.IsVisibleToCustomer);
        // Setting the same value again is a no-op, not a second audit entry.
        await controller.SetVisibility(adjusterDoc.Id, new SetDocumentVisibilityRequest(true));
        Assert.Single(context.ActivityLogs, a => a.Action == ActivityAction.DocumentVisibilityChanged);

        Assert.IsType<BadRequestObjectResult>(await controller.SetVisibility(customerDoc.Id, new SetDocumentVisibilityRequest(false)));
        AssertStatus(403, await Controller(context, OtherAdjuster()).SetVisibility(adjusterDoc.Id, new SetDocumentVisibilityRequest(false)));
        Assert.True((await context.ClaimDocuments.FindAsync(customerDoc.Id))!.IsVisibleToCustomer);
    }

    [Fact]
    public async Task CustomerList_ShowsOwnAndSharedFiles_NeverHiddenOnes_OrReviewState()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var claim = SeedClaim(context, seed);
        var own = await CustomerUpload(context, seed, claim);
        var hidden = await AdjusterUpload(context, seed, claim);
        var shared = await AdjusterUpload(context, seed, claim, visible: true);

        var result = Assert.IsType<OkObjectResult>(await Controller(context, Customer(seed)).GetClaimDocuments(claim.Id));
        var list = Assert.IsAssignableFrom<IEnumerable<CustomerClaimDocumentDto>>(result.Value).ToList();

        Assert.Equal(new[] { own.Id, shared.Id }.OrderBy(x => x), list.Select(d => d.Id).OrderBy(x => x));
        Assert.DoesNotContain(list, d => d.Id == hidden.Id);
        // The customer shape has no review, uploader or storage fields at all.
        Assert.DoesNotContain(typeof(CustomerClaimDocumentDto).GetProperties(),
            p => p.Name.Contains("Review") || p.Name.Contains("UploadedBy") || p.Name.Contains("Storage") || p.Name.Contains("Visible"));
    }

    [Fact]
    public async Task AdjusterList_ShowsEverything_AndFiltersByClaim()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var claim = SeedClaim(context, seed);
        var other = SeedClaim(context, seed);
        await CustomerUpload(context, seed, claim);
        await AdjusterUpload(context, seed, claim);
        await CustomerUpload(context, seed, other);

        var result = Assert.IsType<OkObjectResult>(await Controller(context, Adjuster(seed)).GetClaimDocuments(claim.Id));
        var list = Assert.IsAssignableFrom<IEnumerable<ClaimDocumentDto>>(result.Value).ToList();

        Assert.Equal(2, list.Count);
        Assert.All(list, d => Assert.Equal(claim.Id, d.ClaimId));
        Assert.Contains(list, d => !d.IsVisibleToCustomer);
    }

    [Fact]
    public async Task CustomerDownload_OfHiddenFile_IsNotFound_SharedFile_IsServed()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var claim = SeedClaim(context, seed);
        var hidden = await AdjusterUpload(context, seed, claim);
        var shared = await AdjusterUpload(context, seed, claim, visible: true);
        var customer = Controller(context, Customer(seed));

        Assert.IsType<NotFoundResult>(await customer.GetFile(hidden.Id));
        Assert.IsType<FileStreamResult>(await customer.GetFile(shared.Id));
        Assert.IsType<FileStreamResult>(await Controller(context, Adjuster(seed)).GetFile(hidden.Id));
    }
}
