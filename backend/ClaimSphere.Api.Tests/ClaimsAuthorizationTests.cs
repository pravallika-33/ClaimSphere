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

// Server-side scoping: workflow actions only for the assigned adjuster, single-claim reads
// scoped like the list, and internal claim notes never returned to customers.
public class ClaimsAuthorizationTests
{
    private static ClaimsController BuildClaimsController(Data.ApplicationDbContext context, ClaimsPrincipal user)
    {
        return TestClaimsController.Build(context, user);
    }

    private static ClaimNotesController BuildNotesController(Data.ApplicationDbContext context, ClaimsPrincipal user) =>
        new(context)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = user } },
        };

    private static Employee AddOtherAdjuster(Data.ApplicationDbContext context, TestSeed seed)
    {
        var other = new Employee
        {
            FirstName = "Otto",
            LastName = "Other",
            Email = "otto@test.com",
            Role = EmployeeRole.Adjuster,
            AdjusterLevel = AdjusterLevel.Junior,
            Department = seed.Department,
            DailyCapacity = 5,
            IsActive = true,
        };
        context.Employees.Add(other);
        context.SaveChanges();
        return other;
    }

    private static Claim SeedClaim(Data.ApplicationDbContext context, TestSeed seed, ClaimStatus status)
    {
        var claim = new Claim
        {
            Auto = new AutoClaimDetails { Vehicle = seed.VehicleA },
            ClaimNumber = "CLM-TEST-AUTH",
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
            EstimatedLossAmount = 2000m,
            PoliceReportStatus = PoliceReportStatus.Available,
            Status = status,
            Severity = ClaimSeverity.Low,
        };
        context.Claims.Add(claim);
        context.SaveChanges();
        return claim;
    }

    private static void AssertForbidden(IActionResult result) =>
        Assert.Equal(StatusCodes.Status403Forbidden, Assert.IsType<ObjectResult>(result).StatusCode);

    public static TheoryData<ClaimStatus, string> ActionsWithValidStartStatus => new()
    {
        { ClaimStatus.New, "start-review" },
        { ClaimStatus.UnderReview, "approve" },
        { ClaimStatus.UnderReview, "deny" },
        { ClaimStatus.UnderReview, "request-more-info" },
        { ClaimStatus.MoreInfoRequired, "resume-review" },
        { ClaimStatus.Approved, "start-settlement" },
        { ClaimStatus.SettlementInProgress, "record-settlement" },
        { ClaimStatus.SettlementInProgress, "close" },
        { ClaimStatus.Denied, "close" },
    };

    private static Task<IActionResult> Run(ClaimsController controller, string action, int id) => action switch
    {
        "start-review" => controller.StartReview(id),
        "approve" => controller.Approve(id, new ApproveClaimRequest(DecisionType.Full, "Approved.", "Internal.")),
        "deny" => controller.Deny(id, new DenyClaimRequest("Reason", "Internal.")),
        "request-more-info" => controller.RequestMoreInfo(id, new RequestMoreInfoRequest("Please send a document.", null)),
        "resume-review" => controller.ResumeReview(id),
        "start-settlement" => controller.StartSettlement(id),
        "record-settlement" => controller.RecordSettlement(id, new RecordSettlementRequest(100m, SettlementMethod.Check, null, null)),
        "close" => controller.CloseClaim(id),
        _ => throw new ArgumentOutOfRangeException(nameof(action)),
    };

    [Theory]
    [MemberData(nameof(ActionsWithValidStartStatus))]
    public async Task WorkflowAction_ByUnassignedAdjuster_IsForbiddenAndLeavesStatusUnchanged(ClaimStatus startStatus, string action)
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var other = AddOtherAdjuster(context, seed);
        var claim = SeedClaim(context, seed, startStatus);
        var controller = BuildClaimsController(context, TestPrincipal.ForEmployee(other.Id, "Adjuster"));

        AssertForbidden(await Run(controller, action, claim.Id));
        Assert.Equal(startStatus, (await context.Claims.FindAsync(claim.Id))!.Status);
        Assert.Empty(context.InformationRequests);
    }

    [Fact]
    public async Task WorkflowAction_OnMissingClaim_ReturnsNotFound()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var controller = BuildClaimsController(context, TestPrincipal.ForEmployee(seed.Adjuster.Id, "Adjuster"));

        Assert.IsType<NotFoundResult>(await controller.StartReview(9999));
    }

    [Fact]
    public async Task GetClaim_IsScopedLikeTheList()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var other = AddOtherAdjuster(context, seed);
        var claim = SeedClaim(context, seed, ClaimStatus.New);

        Assert.IsType<OkObjectResult>(await BuildClaimsController(context, TestPrincipal.ForCustomer(seed.CustomerA.Id)).GetClaim(claim.Id));
        Assert.IsType<OkObjectResult>(await BuildClaimsController(context, TestPrincipal.ForEmployee(seed.Adjuster.Id, "Adjuster")).GetClaim(claim.Id));
        Assert.IsType<OkObjectResult>(await BuildClaimsController(context, TestPrincipal.ForEmployee(other.Id, "Admin")).GetClaim(claim.Id));

        AssertForbidden(await BuildClaimsController(context, TestPrincipal.ForCustomer(seed.CustomerB.Id)).GetClaim(claim.Id));
        AssertForbidden(await BuildClaimsController(context, TestPrincipal.ForEmployee(other.Id, "Adjuster")).GetClaim(claim.Id));

        Assert.IsType<NotFoundResult>(await BuildClaimsController(context, TestPrincipal.ForCustomer(seed.CustomerA.Id)).GetClaim(9999));
    }

    [Fact]
    public async Task GetClaimNotes_IsForbiddenForCustomers_AndScopedForAdjusters()
    {
        using var context = TestDb.Create();
        var seed = TestSeed.Build(context);
        var other = AddOtherAdjuster(context, seed);
        var claim = SeedClaim(context, seed, ClaimStatus.UnderReview);
        context.ClaimNotes.Add(new ClaimNote { ClaimId = claim.Id, EmployeeId = seed.Adjuster.Id, Text = "Internal" });
        context.SaveChanges();

        // The claim's own customer still cannot read its internal notes.
        AssertForbidden(await BuildNotesController(context, TestPrincipal.ForCustomer(seed.CustomerA.Id)).GetClaimNotes());

        var assigned = Assert.IsType<OkObjectResult>(
            await BuildNotesController(context, TestPrincipal.ForEmployee(seed.Adjuster.Id, "Adjuster")).GetClaimNotes());
        Assert.Single(Assert.IsAssignableFrom<IEnumerable<ClaimNote>>(assigned.Value));

        var unassigned = Assert.IsType<OkObjectResult>(
            await BuildNotesController(context, TestPrincipal.ForEmployee(other.Id, "Adjuster")).GetClaimNotes());
        Assert.Empty(Assert.IsAssignableFrom<IEnumerable<ClaimNote>>(unassigned.Value));
    }
}
