using ClaimSphere.Api.Controllers;
using ClaimSphere.Api.Models;
using ClaimSphere.Api.Services;
using ClaimSphere.Api.Tests.Helpers;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Xunit;

namespace ClaimSphere.Api.Tests;

// Adjuster-side verification reuses the FNOL eligibility rules against the claim's own
// data, and gates "complete verification" on status, checks and open information requests.
public class ClaimVerificationTests
{
    // Facts follow the linked coverages, as ClaimCreationService would derive them.
    private static Claim SeedClaim(
        Data.ApplicationDbContext context, TestSeed seed, ClaimStatus status, params PolicyCoverage[] claimedCoverages) =>
        SeedClaim(context, seed, status, new DateOnly(2026, 9, 1), otherPersonInjured: false, claimedCoverages);

    private static Claim SeedClaim(
        Data.ApplicationDbContext context, TestSeed seed, ClaimStatus status, DateOnly incidentDate,
        bool otherPersonInjured, params PolicyCoverage[] claimedCoverages)
    {
        var claim = new Claim
        {
            Auto = new AutoClaimDetails { Vehicle = seed.VehicleA, OwnVehicleDamaged = claimedCoverages.Any(c => c.CoverageType is CoverageType.Collision or CoverageType.Comprehensive), OtherPersonInjured = otherPersonInjured, NeededTowingOrRental = claimedCoverages.Any(c => c.CoverageType == CoverageType.RoadsideMobility) },
            ClaimNumber = "CLM-TEST-VER",
            Policy = seed.PolicyA,
            Customer = seed.CustomerA,
            Department = seed.Department,
            AssignedEmployee = seed.Adjuster,
            IncidentType = IncidentType.CollisionWithVehicleOrObject,
            IncidentTypeLabel = "Collision",
            IncidentDescription = "Test",
            IncidentDate = incidentDate,
            IncidentTime = new TimeOnly(9, 0),
            IncidentLocation = "123 Test St",
            EstimatedLossAmount = 2000m,
            PoliceReportStatus = PoliceReportStatus.Available,
            Status = status,
            Severity = ClaimSeverity.Low,
        };
        context.Claims.Add(claim);
        foreach (var coverage in claimedCoverages)
        {
            context.ClaimCoverages.Add(new ClaimCoverage { Claim = claim, PolicyCoverage = coverage });
        }
        context.SaveChanges();
        return claim;
    }

    private static ClaimVerificationResult Verification(IActionResult result) =>
        Assert.IsType<ClaimVerificationResult>(Assert.IsType<OkObjectResult>(result).Value);

    [Fact]
    public async Task Verification_ForValidCollisionClaim_PassesAndListsAllPolicyCoverages()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var claim = SeedClaim(context, seed, ClaimStatus.UnderReview, seed.PolicyACollision, seed.PolicyARoadside);
        var controller = TestClaimsController.Build(context, TestPrincipal.ForEmployee(seed.Adjuster.Id, "Adjuster"));

        var result = Verification(await controller.GetVerification(claim.Id));

        Assert.True(result.ChecksPassed);
        Assert.True(result.CanComplete);
        Assert.All(result.Checks, c => Assert.True(c.Passed));
        // Every coverage on the policy is listed, with claimed ones flagged (multi-coverage preserved).
        Assert.Equal(3, result.Coverages.Count);
        var collision = result.Coverages.Single(c => c.CoverageType == CoverageType.Collision);
        Assert.True(collision.IsClaimed);
        Assert.Equal(500m, collision.Deductible);
        Assert.Equal(15000m, collision.Limit);
        Assert.Equal(EligibilityCheckOutcome.PotentiallyCovered, collision.Outcome);
        Assert.True(result.Coverages.Single(c => c.CoverageType == CoverageType.RoadsideMobility).IsClaimed);
        Assert.False(result.Coverages.Single(c => c.CoverageType == CoverageType.Comprehensive).IsClaimed);
        // Documents are optional: zero documents does not block verification.
        Assert.Equal(0, result.DocumentCount);
    }

    [Fact]
    public async Task Verification_ShowsAReportedInjury_AsNotIncluded_WithoutFailingChecks()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        // PolicyA has no Bodily Injury coverage; the injury is still a recorded fact.
        var claim = SeedClaim(context, seed, ClaimStatus.UnderReview, new DateOnly(2026, 9, 1),
            otherPersonInjured: true, seed.PolicyACollision);
        var controller = TestClaimsController.Build(context, TestPrincipal.ForEmployee(seed.Adjuster.Id, "Adjuster"));

        var result = Verification(await controller.GetVerification(claim.Id));

        Assert.True(result.ChecksPassed);
        Assert.True(result.CanComplete);
        var injury = result.Components.Single(c => c.Fact == IncidentFact.OtherPersonInjured);
        Assert.Equal(CoverageType.BodilyInjuryLiability, injury.CoverageType);
        Assert.False(injury.IsIncluded);
        Assert.True(result.Components.Single(c => c.Fact == IncidentFact.OwnVehicleDamaged).IsIncluded);
    }

    [Fact]
    public async Task CompleteVerification_Succeeds_SetsTimestampAndLogsActivity()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var claim = SeedClaim(context, seed, ClaimStatus.UnderReview, seed.PolicyACollision);
        var controller = TestClaimsController.Build(context, TestPrincipal.ForEmployee(seed.Adjuster.Id, "Adjuster"));

        Assert.IsType<OkObjectResult>(await controller.CompleteVerification(claim.Id));

        Assert.NotNull((await context.Claims.FindAsync(claim.Id))!.VerificationCompletedAt);
        Assert.Single(context.ActivityLogs, a => a.ClaimId == claim.Id && a.Action == ActivityAction.CoverageChecked);

        // Completing twice is rejected rather than logging a duplicate event.
        Assert.IsType<BadRequestObjectResult>(await controller.CompleteVerification(claim.Id));
        Assert.Single(context.ActivityLogs, a => a.Action == ActivityAction.CoverageChecked);
    }

    [Fact]
    public async Task CompleteVerification_IsRejected_WhenNotUnderReview_OrRequestOpen_OrChecksFail()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var controller = TestClaimsController.Build(context, TestPrincipal.ForEmployee(seed.Adjuster.Id, "Adjuster"));

        var newClaim = SeedClaim(context, seed, ClaimStatus.New, seed.PolicyACollision);
        Assert.IsType<BadRequestObjectResult>(await controller.CompleteVerification(newClaim.Id));

        var withOpenRequest = SeedClaim(context, seed, ClaimStatus.UnderReview, seed.PolicyACollision);
        context.InformationRequests.Add(new InformationRequest
        {
            ClaimId = withOpenRequest.Id,
            RequestedByEmployeeId = seed.Adjuster.Id,
            Message = "Please send the repair estimate.",
            Status = InformationRequestStatus.Open,
        });
        context.SaveChanges();
        Assert.IsType<BadRequestObjectResult>(await controller.CompleteVerification(withOpenRequest.Id));

        // Incident before the policy period: a real verification failure.
        var failingChecks = SeedClaim(context, seed, ClaimStatus.UnderReview, new DateOnly(2025, 12, 31),
            otherPersonInjured: false, seed.PolicyACollision);
        Assert.IsType<BadRequestObjectResult>(await controller.CompleteVerification(failingChecks.Id));

        Assert.All(context.Claims.ToList(), c => Assert.Null(c.VerificationCompletedAt));
        Assert.Empty(context.ActivityLogs);
    }

    private static void AddDocument(Data.ApplicationDbContext context, Claim claim, DocumentReviewStatus status)
    {
        context.ClaimDocuments.Add(new ClaimDocument
        {
            ClaimId = claim.Id,
            DocumentType = ClaimDocumentType.DamagePhoto,
            FileName = "photo.jpg",
            StoragePath = $"uploads/{claim.Id}/photo.jpg",
            IsVisibleToCustomer = true,
            ReviewStatus = status,
        });
        context.SaveChanges();
    }

    [Fact]
    public async Task Verification_IsBlocked_UntilEveryDocumentIsReviewed()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var claim = SeedClaim(context, seed, ClaimStatus.UnderReview, seed.PolicyACollision);
        var controller = TestClaimsController.Build(context, TestPrincipal.ForEmployee(seed.Adjuster.Id, "Adjuster"));
        AddDocument(context, claim, DocumentReviewStatus.Reviewed);
        AddDocument(context, claim, DocumentReviewStatus.PendingReview);
        AddDocument(context, claim, DocumentReviewStatus.NeedsAttention);

        var result = Verification(await controller.GetVerification(claim.Id));
        Assert.Equal(3, result.DocumentCount);
        Assert.Equal(1, result.ReviewedDocumentCount);
        Assert.Equal(1, result.PendingReviewDocumentCount);
        Assert.Equal(1, result.NeedsAttentionDocumentCount);
        Assert.False(result.CanComplete);
        Assert.Contains("1 document(s) not yet reviewed.", result.BlockingReasons);
        Assert.Contains("1 document(s) need attention.", result.BlockingReasons);
        Assert.IsType<BadRequestObjectResult>(await controller.CompleteVerification(claim.Id));

        foreach (var doc in context.ClaimDocuments.Where(d => d.ClaimId == claim.Id))
        {
            doc.ReviewStatus = DocumentReviewStatus.Reviewed;
        }
        context.SaveChanges();

        Assert.True(Verification(await controller.GetVerification(claim.Id)).CanComplete);
        Assert.IsType<OkObjectResult>(await controller.CompleteVerification(claim.Id));
    }

    [Fact]
    public async Task NewCustomerUpload_AfterReview_BlocksVerificationAgain()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var claim = SeedClaim(context, seed, ClaimStatus.UnderReview, seed.PolicyACollision);
        var claims = TestClaimsController.Build(context, TestPrincipal.ForEmployee(seed.Adjuster.Id, "Adjuster"));
        AddDocument(context, claim, DocumentReviewStatus.Reviewed);
        Assert.True(Verification(await claims.GetVerification(claim.Id)).CanComplete);

        var storageRoot = Path.Combine(Path.GetTempPath(), "claimsphere-ver-" + Guid.NewGuid());
        try
        {
            var documents = TestClaimDocumentsController.Build(context, TestPrincipal.ForCustomer(seed.CustomerA.Id), new LocalFileStorage(storageRoot));
            Assert.IsType<CreatedResult>(await documents.UploadDocument(new UploadClaimDocumentRequest
            {
                ClaimId = claim.Id, DocumentType = ClaimDocumentType.DamagePhoto, File = TestClaimDocumentsController.Pdf("more.pdf"),
            }));
        }
        finally
        {
            if (Directory.Exists(storageRoot)) Directory.Delete(storageRoot, recursive: true);
        }

        var result = Verification(await claims.GetVerification(claim.Id));
        Assert.False(result.CanComplete);
        Assert.Equal(1, result.PendingReviewDocumentCount);
    }

    [Fact]
    public async Task Verification_IsForbiddenForUnassignedAdjusterAndCustomer()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var claim = SeedClaim(context, seed, ClaimStatus.UnderReview, seed.PolicyACollision);

        var other = TestClaimsController.Build(context, TestPrincipal.ForEmployee(999, "Adjuster"));
        Assert.Equal(StatusCodes.Status403Forbidden, Assert.IsType<ObjectResult>(await other.GetVerification(claim.Id)).StatusCode);
        Assert.Equal(StatusCodes.Status403Forbidden, Assert.IsType<ObjectResult>(await other.CompleteVerification(claim.Id)).StatusCode);

        var customer = TestClaimsController.Build(context, TestPrincipal.ForCustomer(seed.CustomerA.Id));
        Assert.Equal(StatusCodes.Status403Forbidden, Assert.IsType<ObjectResult>(await customer.GetVerification(claim.Id)).StatusCode);
    }
}
